"""Check the serialized dependencies of the scenes selected for a Unity build."""

import argparse
from pathlib import Path
import re
import sys


GUID = re.compile(rb"(?m)^guid:\s*([0-9a-fA-F]{32})\b")
REFERENCE = re.compile(rb"\b(?:guid|m_AssetGUID):[ \t]*([0-9a-fA-F]{32})\b")
PLACEHOLDER = re.compile(
    rb"""(?m)^[ \t]*(?:m_Name:|propertyPath:[ \t]*m_Name\r?\n[ \t]*value:)[ \t]*['"]?\[PLACEHOLDER\]"""
)


def enabled_scenes():
    settings = Path("ProjectSettings/EditorBuildSettings.asset").read_text(encoding="utf-8-sig")
    entries = re.findall(r"(?m)^\s*- enabled: (\d+)\s*\n[ \t]+path: (.+)$", settings)
    return [Path(value.strip().strip("\"'")) for enabled, value in entries if enabled == "1"]


def selected_dependencies(scenes):
    """Resolve direct references, nested prefabs, AssetReferences and importer remaps by GUID."""
    assets_by_guid = {}
    for root in (Path("Assets"), Path("Packages")):
        for meta in root.rglob("*.meta"):
            with meta.open("rb") as stream:
                # Unity writes the asset's own GUID in the top-level meta header.
                guid = GUID.search(stream.read(512))
            if guid:
                assets_by_guid[guid[1].lower()] = meta.with_suffix("")

    pending = list(scenes)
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
        if PLACEHOLDER.search(text):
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
    except (OSError, ValueError) as error:
        print(f"Build scene validation failed: {error}", file=sys.stderr)
        return 2
    for asset in placeholders:
        print(f"[PLACEHOLDER] {asset}")
    print(f"Placeholder scene/dependency files: {len(placeholders)}")
    return int(bool(placeholders) and args.mode == "release")


if __name__ == "__main__":
    sys.exit(main())
