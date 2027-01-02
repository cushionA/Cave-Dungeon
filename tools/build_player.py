"""Build a Player from an isolated copy, retaining vendor assets in the working project."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[1]
DEMO_LIST = ROOT / "config" / "player-demo-audio.txt"
EXPEDITION = ["Assets/Scenes/ExpeditionBootstrap.unity"]
TARGETS = ["StandaloneWindows64", "StandaloneLinux64", "WebGL", "Android", "iOS"]
RIDER = "com.unity.ide.rider"


def resolved_rider(root):
    # UPM can try to download Rider again in a fresh project despite PackageCache.
    # Only promote the registry package Unity actually resolved for this project.
    packages = root / "Packages"
    manifest = json.loads((packages / "manifest.json").read_text(encoding="utf-8-sig"))
    version = manifest["dependencies"].get(RIDER)
    if (packages / RIDER / "package.json").is_file() or not re.match(r"^\d+\.", version or ""):
        return None

    try:
        lock = json.loads((packages / "packages-lock.json").read_text(encoding="utf-8-sig"))["dependencies"][RIDER]
        if lock["source"] != "registry" or lock["url"] != "https://packages.unity.com" or lock["version"] != version:
            raise ValueError("packages-lock.json")
        resolution = root / "Library/PackageManager/projectResolution.json"
        resolved = json.loads(resolution.read_text(encoding="utf-8-sig"))["outputs"][f"{RIDER}@{version}"]
        fingerprint = resolved["fingerprint"]
        if (resolved["name"] != RIDER or resolved["version"] != version or resolved["source"] != "registry"
                or not re.fullmatch(r"[0-9a-f]{40}", fingerprint)):
            raise ValueError("projectResolution.json")
        cache = root / "Library/PackageCache" / f"{RIDER}@{fingerprint[:12]}"
        if cache.is_symlink() or Path(resolved["resolvedPath"]) != cache:
            raise ValueError("PackageCache")
        package = json.loads((cache / "package.json").read_text(encoding="utf-8-sig"))
        if package["name"] != RIDER or package["version"] != version:
            raise ValueError("package.json")
        # Unity 6.7 moved _fingerprint from package.json to the project's install.db.
        install = resolution.with_name("install.db")
        installed = (json.loads(install.read_text(encoding="utf-8-sig"))["packages"][RIDER]["fingerprint"]
                     if install.exists() else package["_fingerprint"])
        if installed != fingerprint:
            raise ValueError("PackageCache fingerprint")
    except (OSError, ValueError, KeyError, TypeError) as error:
        raise ValueError(
            f"Cannot reuse {RIDER}@{version}. Open the source project in Unity, resolve packages "
            f"in Package Manager and retry the build. ({error})"
        ) from error
    return cache


IMMUTABLE_MEDIA_SUFFIXES = frozenset({
    ".fbx", ".obj", ".glb", ".gltf", ".blend",
    ".wav", ".mp3", ".ogg", ".aif", ".aiff", ".flac",
    ".png", ".jpg", ".jpeg", ".tga", ".tif", ".tiff", ".psd", ".exr", ".hdr",
    ".mp4", ".mov", ".webm",
})


def _copy_asset_file(src, dst):
    if Path(src).suffix.lower() in IMMUTABLE_MEDIA_SUFFIXES and not os.path.islink(src):
        try:
            os.link(src, dst)
            return dst
        except OSError:
            pass
    return shutil.copy2(src, dst)


def stage_project(root, stage, demos, link_media=True):
    rider = resolved_rider(root)
    shutil.copytree(root / "Assets", stage / "Assets",
                    copy_function=_copy_asset_file if link_media else shutil.copy2)
    for name in ("Packages", "ProjectSettings"):
        shutil.copytree(root / name, stage / name)

    # Retain resolved Git packages and compiled shader variants when available.
    # The Editor can update both copies without changing the source checkout.
    for cache in ("PackageCache", "ShaderCache"):
        source_cache = root / "Library" / cache
        if source_cache.is_dir():
            shutil.copytree(source_cache, stage / "Library" / cache)

    if rider:
        (stage / rider.relative_to(root)).rename(stage / "Packages" / RIDER)

    excluded = []
    for path in demos:
        source = stage / path
        if not source.is_file():
            continue
        # Keep the GUID and the clip together. A real scene reference will still
        # resolve and the builder can report it instead of shipping a broken link.
        relocated = path.replace("/Resources/", "/PlayerBuildDemoAudio/")
        if relocated == path:
            raise ValueError(f"Expected a Resources asset in the demo list: {path}")
        dest = stage / relocated
        meta = Path(str(source) + ".meta")
        dest_meta = Path(str(dest) + ".meta")
        if not meta.is_file() or dest.exists() or dest_meta.exists():
            raise ValueError(f"Cannot preserve the demo GUID in the build copy: {path}")
        dest.parent.mkdir(parents=True, exist_ok=True)
        source.rename(dest)
        meta.rename(dest_meta)
        excluded.extend((path, relocated))
    return excluded


def build(args):
    il2cpp = getattr(args, "il2cpp", False)
    if il2cpp and args.target not in ("StandaloneLinux64", "StandaloneWindows64"):
        raise ValueError("--il2cpp requires a Standalone Linux or Windows target.")
    probe = getattr(args, "expedition_probe", False)
    if probe and (args.mode != "mock" or args.scenes != "expedition" or args.scene
                  or args.target != "StandaloneLinux64"):
        raise ValueError("--expedition-probe requires a Linux mock build with --scenes expedition.")
    explicit = args.scene or (EXPEDITION if args.scenes in ("expedition", "long-expedition") else [])
    for scene in explicit:
        if not scene.startswith("Assets/") or ".." in Path(scene).parts or not scene.endswith(".unity") or not (ROOT / scene).is_file():
            raise ValueError(f"Expected a project-relative Unity scene: {scene}")
    output = args.output.resolve()
    report = args.report.resolve() if args.report else None
    inputs = [ROOT / name for name in ("Assets", "Packages", "ProjectSettings", "Library")]
    for dest in (output, report):
        if dest is not None and (dest == ROOT or any(dest.is_relative_to(path) for path in inputs)):
            raise ValueError(f"Choose a build destination outside the project's inputs: {dest}")
    if report == output:
        raise ValueError("The build output and report must have different paths.")

    pin = ROOT / "tools/ensure_pixel_crushers.py"
    if Path(os.getenv("CAVE_PRIVATE_ASSETS_DIR", "/workspace/.cave-dungeon/private-assets")).is_dir() and pin.is_file():
        subprocess.run([sys.executable, "-B", pin, "--download"], cwd=ROOT, check=True)
    validation = ["bash", str(ROOT / ".claude/hooks/pre-build-validate.sh"),
                  "--release" if args.mode == "release" else "--dev"]
    for path in explicit:
        validation.extend(["--scene", path])
    subprocess.run(validation, cwd=ROOT, check=True)

    development = args.mode == "development"
    demos = [] if development else DEMO_LIST.read_text(encoding="utf-8").splitlines()
    output.parent.mkdir(parents=True, exist_ok=True)
    # Shader compilation and imported assets can occupy gigabytes. Use the build
    # destination's disk even on hosts whose system temp directory is RAM-backed.
    with tempfile.TemporaryDirectory(prefix=".cave-player-stage-", dir=output.parent) as tmp:
        Path(tmp, ".gitignore").write_text("*\n", encoding="utf-8")
        stage = Path(tmp) / "project"
        excluded = stage_project(ROOT, stage, demos, link_media=not getattr(args, "copy_all", False))
        if probe:
            # Only the temporary mock project can auto-launch a new expedition.
            source = Path(__file__).with_name("ExpeditionPlayerProbe.cs")
            with (stage / "Assets/MyAsset/ExpeditionPlayerProbe.cs").open("xb") as dest:
                dest.write(source.read_bytes())
        request = Path(tmp) / "request.json"
        request.write_text(json.dumps({
            "target": args.target, "scenes": explicit, "output": str(output), "development": development,
            "longExpedition": args.scenes == "long-expedition", "il2cpp": il2cpp,
            "forbidden": excluded, "report": str(report) if report else "",
        }), encoding="utf-8")
        command = ["unity", "build", str(stage), "--target", args.target,
                   "--execute-method", "CavePlayerBuilder.Build", "--output", str(output), "--allow-dirty-build"]
        subprocess.run(command, env={**os.environ, "CAVE_PLAYER_BUILD_REQUEST": str(request)}, check=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--target", required=True, choices=TARGETS)
    parser.add_argument("--output", required=True, type=Path, help="Unity Player locationPathName")
    parser.add_argument("--expedition-probe", action="store_true",
                        help="include the opt-in Linux expedition smoke test in a mock build only")
    parser.add_argument("--il2cpp", action="store_true", help="Use IL2CPP and minimal stripping in the isolated PC build")
    parser.add_argument("--report", type=Path, help="write a JSON summary of the successful BuildReport")
    parser.add_argument("--mode", choices=["release", "mock", "development"], default="release")
    parser.add_argument("--copy-all", action="store_true",
                        help="copy all Assets files instead of hardlinking immutable media files")
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--scenes", choices=["enabled", "expedition", "long-expedition"], default="enabled")
    group.add_argument("--scene", action="append", help="repeat for each scene in build order")
    try:
        build(parser.parse_args())
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"Player build failed: {error}\n")


if __name__ == "__main__":
    main()
