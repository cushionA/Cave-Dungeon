"""Check the serialized dependencies of the scenes selected for a Unity build."""

import argparse
from pathlib import Path
import re
import sys


GUID = re.compile(rb"(?m)^guid:\s*([0-9a-fA-F]{32})\b")
REFERENCE = re.compile(rb"\b(?:guid|m_AssetGUID):[ \t]*([0-9a-fA-F]{32})\b")
ADDRESSABLE_ENTRY = re.compile(rb"(?m)^  - m_GUID:(.*)$")
ADDRESSABLE_ADDRESS = re.compile(r"(?m)^    m_Address:[ \t]*(.+)$")
EXPEDITION_BOOTSTRAP = Path("Assets/Scenes/ExpeditionBootstrap.unity")
EXPEDITION_SCENE_LOADING = Path("Assets/MyAsset/Runtime/Streaming/ExpeditionSceneLoading.cs")
# Extra scenes are checked only in the groups that own the expedition routes.
EXPEDITION_SCENE_GROUPS = {"Expedition_Scenes", "Stage_PassageA", "Stage_PassageB", "Stage_EchoGrotto", "Stage_LongExpedition"}
# PR CI では未導入の Input System・SRP の直接登録。アドレスだけでは shader/urp/lit を区別できない。
PACKAGE_GUIDS = {
    b"ca9f5fa95ffab41fb9a615ab714db018",  # DefaultInputActions
    b"933532a4fcc9baf4fa0491de14d08ed7",  # URP Lit shader
    b"36e335017ad71d54fbb10842863188ae",  # FallbackShader
    b"31321ba15b8f8eb4c954353edc038b1d",  # Lit material
    b"9452ae1262a74094f8a68013fbcd1834",  # Mesh2D-Lit-Default material
    b"4e90a8289da1f3943885176e4f83e35c",  # Mesh2D-Lit-Default shader
    b"650dd9526735d5b46b79224bc6e94025",  # Unlit
    b"e6e9a19c3678ded42a3bc431ebef7dbd",  # FallbackError
    # 固定版 Dialogue System。Git だけの台帳検査に限り外部扱い。ビルド前は実体を検査する。
    b"f40d1072f56eeb04f9c104b7c4a8811f",  # basic-standard-ui-quest-log-window
    b"a5c98dfcec76e1847a0aa8d7c8a93459",  # basic-standard-ui-selector-elements
    b"720348da784b8fa49a7c48365da6f1b1",  # basic-standard-quest-tracker-hud
    b"bce5574197591314c953c9c745d8c670",  # basicuitoolkitdialogueui
}
# Placeholder objects use the [PLACEHOLDER] name prefix; placeholder files use PLACEHOLDER_.
PLACEHOLDER = re.compile(
    rb"""(?m)^[ \t]*(?:m_Name:|propertyPath:[ \t]*m_Name\r?\n[ \t]*value:)[ \t]*['"]?((?:\[PLACEHOLDER\]|PLACEHOLDER_)[^'"\r\n]*)"""
)
PLACEHOLDER_FILE_PREFIX = "PLACEHOLDER_"


def placeholder_names(text):
    """Placeholder names in a serialized Unity file, from m_Name and prefab name overrides."""
    return [match.group(1).decode("utf-8", "replace").rstrip() for match in PLACEHOLDER.finditer(text)]


def enabled_scenes(*, root=Path(".")):
    settings = (root / "ProjectSettings/EditorBuildSettings.asset").read_text(encoding="utf-8-sig")
    entries = re.findall(r"(?m)^\s*- enabled: (\d+)\s*\n[ \t]+path: (.+)$", settings)
    return [Path(value.strip().strip("\"'")) for enabled, value in entries if enabled == "1"]


def included_catalog_entries(assets_by_guid, *, scenes_only=False, root=Path("."), allow_packages=False):
    def resolve(guid):
        path = assets_by_guid.get(guid.lower())
        return root / path if path is not None else None

    settings = root / "Assets/AddressableAssetsData/AddressableAssetSettings.asset"
    if not settings.is_file():
        raise ValueError("The expedition bootstrap requires an Addressables catalog.")
    data = settings.read_bytes().replace(b"\r\n", b"\n")
    _, marker, groups = data.partition(b"\n  m_GroupAssets:\n")
    group_refs = groups.split(b"\n  m_BuildSettings:", 1)[0]
    if not marker or not REFERENCE.search(group_refs):
        raise ValueError("The expedition Addressables catalog contains no groups.")
    for guid in REFERENCE.findall(group_refs):
        group = resolve(guid)
        if group is None or not group.is_file():
            raise ValueError(f"Missing Addressables group {guid.decode()}.")
        group_data = group.read_bytes().replace(b"\r\n", b"\n")
        schema_refs = group_data.split(b"\n  m_SchemaSet:", 1)[-1]
        schemas = []
        for key in REFERENCE.findall(schema_refs):
            schema = resolve(key)
            if schema is None or not schema.is_file():
                raise ValueError(f"Missing Addressables schema {key.decode()} from {group}.")
            schemas.append(schema.read_bytes())
        included = [schema for schema in schemas if re.search(rb"(?m)^  m_IncludeInBuild: 1\s*$", schema)]
        if not included:
            continue
        has_addresses = any(not re.search(rb"(?m)^  m_IncludeAddressInCatalog: 0\s*$", schema) for schema in included)
        entries = list(ADDRESSABLE_ENTRY.finditer(group_data))
        for i, entry in enumerate(entries):
            guid = entry[1].strip().lower()
            asset = resolve(guid)
            end = entries[i + 1].start() if i + 1 < len(entries) else len(group_data)
            field = ADDRESSABLE_ADDRESS.search(group_data[entry.end():end].decode("utf-8"))
            address = field[1].strip().strip("\"'") if field else None
            if scenes_only and not ((address or "").endswith(".unity") or (asset and asset.suffix == ".unity")):
                continue
            if asset is None or not asset.exists():
                if allow_packages and guid in PACKAGE_GUIDS:
                    continue
                raise ValueError(f"Missing Addressable asset {address or asset or '(unnamed)'} "
                                 f"(GUID {guid.decode()}) from {group}.")
            yield group, address, asset, has_addresses


EXPEDITION_WORLD_CATALOG_SCRIPT = Path("Assets/MyAsset/Core/Map/ExpeditionWorldCatalog.cs.meta")


def world_catalog_scene_paths(root=Path(".")):
    meta = root / EXPEDITION_WORLD_CATALOG_SCRIPT
    if not meta.is_file():
        return set()
    match = GUID.search(meta.read_bytes())
    if not match:
        return set()
    script_guid = match[1].lower()
    script_pattern = re.compile(rb"(?m)^  m_script: \{[^\n]*\bguid: " + script_guid + rb"\b")
    paths = {}
    assets_root = root / "Assets"
    if not assets_root.is_dir():
        return set()
    for asset in assets_root.rglob("*.asset"):
        raw = asset.read_bytes().replace(b"\r\n", b"\n")
        if not script_pattern.search(raw.lower()):
            continue
        text = raw.decode("utf-8-sig", errors="replace")
        raw_values = [v.strip().strip("\"'") for v in re.findall(r"(?m)^[ \t]+(?:-[ \t]+)?scenePath:[ \t]*(.*)$", text)]
        for block in re.findall(r"(?m)^  additionalScenePaths:[ \t]*\n((?:  - .*(?:\n|$))*)", text):
            raw_values.extend(v.strip().strip("\"'") for v in re.findall(r"(?m)^  - [ \t]*(.*)$", block))
        for value in raw_values:
            if not value:
                continue
            if not value.startswith("Assets/") or not value.endswith(".unity"):
                raise ValueError(f"Invalid expedition scene path in {asset}: {value}.")
            key = value.casefold()
            if key in paths and paths[key] != value:
                raise ValueError(f"Duplicate scene path in {asset}: {paths[key]} and {value}.")
            paths[key] = value
    return set(paths.values())


def expedition_scene_paths():
    source = EXPEDITION_SCENE_LOADING.read_text(encoding="utf-8-sig")
    source = re.sub(r"//[^\n]*|/\*.*?\*/", "", source, flags=re.DOTALL)
    catalog = re.search(r"\bs_CatalogPaths\s*=\s*\{([^}]*)\}\s*;", source)
    if catalog is None:
        raise ValueError(f"Could not find s_CatalogPaths in {EXPEDITION_SCENE_LOADING}.")
    constants = dict(re.findall(r'\bconst\s+string\s+(\w+)\s*=\s*"([^"\n]+)"\s*;', source))
    paths = {}
    for token in catalog[1].rstrip().rstrip(",").split(","):
        value = token.strip()
        literal = re.fullmatch(r'"([^"\n]+)"', value)
        path = literal[1] if literal else constants.get(value)
        if not path or not path.endswith(".unity") or not path.startswith("Assets/"):
            raise ValueError(f"Invalid expedition scene path in s_CatalogPaths: {value}.")
        # ExpeditionSceneLoading compares these keys with OrdinalIgnoreCase.
        key = path.casefold()
        if key in paths:
            raise ValueError(f"Duplicate path in s_CatalogPaths: {paths[key]} and {path}.")
        paths[key] = path
    for path in sorted(world_catalog_scene_paths()):
        key = path.casefold()
        if key in paths and paths[key] != path:
            raise ValueError(f"Case-conflicting scene path between s_CatalogPaths and catalog asset: {paths[key]} and {path}.")
        paths[key] = path
    return set(paths.values())


def validate_expedition_catalog(entries):
    paths = expedition_scene_paths()
    catalog = {}
    for group, address, asset, has_addresses in entries:
        if (asset.suffix == ".unity" and address not in paths
                and (group.stem in EXPEDITION_SCENE_GROUPS or asset.as_posix() in paths)):
            raise ValueError(f"Expedition catalog scene {asset} ({address}) is missing from s_CatalogPaths.")
        if has_addresses and address in paths:
            catalog.setdefault(address, []).append(asset)

    for path in sorted(paths):
        matches = catalog.get(path, [])
        if len(matches) != 1:
            raise ValueError(f"Expedition scene {path} needs exactly one included catalog address (found {len(matches)}).")
        asset = matches[0]
        if asset.as_posix() != path or not asset.is_file():
            raise ValueError(f"Expedition catalog address {path} resolves to {asset}, not the matching scene GUID.")
    return paths


def addressable_catalog_entries(assets_by_guid):
    entries = list(included_catalog_entries(assets_by_guid))
    validate_expedition_catalog(entries)
    for _, _, asset, _ in entries:
        if asset.is_dir():
            yield from (file for file in asset.rglob("*") if file.is_file() and file.suffix != ".meta")
        else:
            yield asset


def selected_dependencies(scenes):
    """Resolve direct references, nested prefabs, AssetReferences and importer remaps by GUID."""
    assets_by_guid = {}
    for root in (Path("Library/PackageCache"), Path("Packages"), Path("Assets")):
        for meta in root.rglob("*.meta"):
            with meta.open("rb") as stream:
                # Unity writes the asset's own GUID in the top-level meta header.
                guid = GUID.search(stream.read(512))
            if guid:
                assets_by_guid[guid[1].lower()] = meta.with_suffix("")

    pending = list(scenes)
    if any(scene.resolve() == EXPEDITION_BOOTSTRAP.resolve() for scene in scenes):
        pending.extend(addressable_catalog_entries(assets_by_guid))
    visited = set()
    while pending:
        asset = pending.pop()
        if asset in visited:
            continue
        visited.add(asset)
        if asset.is_dir():
            continue
        with asset.open("rb") as stream:
            header = stream.read(16)
            text = header + stream.read() if header.startswith(b"%YAML") else b""
        if not text and asset.suffix in {".unity", ".prefab"}:
            raise ValueError(f"Expected a Unity text-serialized scene or prefab: {asset}")
        # Audio and images have no YAML name, so their file name marks them.
        if asset.name.startswith(PLACEHOLDER_FILE_PREFIX) or PLACEHOLDER.search(text):
            yield asset

        meta = asset.with_suffix(asset.suffix + ".meta")
        importer_data = meta.read_bytes() if meta.is_file() else b""
        for source in (text, importer_data):
            for guid in REFERENCE.findall(source):
                dependency = assets_by_guid.get(guid.lower())
                if dependency and dependency not in visited:
                    pending.append(dependency)


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--mode", choices=("dev", "release"), required=True)
    parser.add_argument("--scene", action="append", type=Path, help="Unity scene path, repeatable")
    args = parser.parse_args()
    try:
        scenes = args.scene or enabled_scenes()
        if not scenes:
            raise ValueError("No enabled build scenes. Specify a build scene with --scene.")
        for scene in scenes:
            if scene.suffix != ".unity" or not scene.is_file() or not scene.resolve().is_relative_to(Path.cwd()):
                raise ValueError(f"Expected an existing project scene: {scene}")
        placeholders = sorted(selected_dependencies(scenes))
        for asset in placeholders:
            print(f"[PLACEHOLDER] {asset}")
        print(f"Placeholder scene/dependency files: {len(placeholders)}")
        errors = []
        # 別の Unity プロジェクトからこのフックを呼んだときに、このリポジトリの台帳と混ぜない。
        if args.mode == "release" and Path.cwd() == Path(__file__).resolve().parents[1]:
            from asset_inventory import release_errors
            errors = release_errors(Path.cwd(), scenes)
    except (ImportError, OSError, ValueError) as error:
        print(f"Build scene validation failed: {error}", file=sys.stderr)
        return 2
    for error in errors:
        print(f"[INVENTORY] {error}")
    return int(args.mode == "release" and bool(placeholders or errors))


if __name__ == "__main__":
    sys.exit(main())
