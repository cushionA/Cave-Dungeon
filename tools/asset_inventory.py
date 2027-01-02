"""ゲームに収録される通常素材を Git 管理のパス・GUID 一覧と照合する。"""
import argparse
from collections import defaultdict, deque
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from asset_impact import AUDIO, AssetIndex, ROOT, git_assets
from asset_promote import DB, MANIFEST, asset_path, encode, file_at, unique_fields
import check_build_placeholders as build

INVENTORY = "designs/asset-inventory.json"
EXCLUDED = {".cs", ".asmdef", ".asmref", ".md"}


def ignored_inclusions(root, folders):
    """Unity の初回インポート前には .meta がなくても収録されるファイルがある。"""
    raw = subprocess.check_output(["git", "ls-files", "-oi", "--exclude-standard", "-z", "--", "Assets"], cwd=root)
    resources = []
    for name in raw.decode().split("\0"):
        if not name or name.endswith(".meta") or "/." in name:
            continue
        if name.startswith(tuple(folders)):
            yield name, "収録フォルダー"
        elif "/Resources/" in name and "/Editor/" not in name:
            resources.append(Path(name))
    if resources:
        # フォルダー全体を Git 管理から外した私有プラグインは対象外。
        dirs = {p.parent.as_posix() for p in resources}
        result = subprocess.run(["git", "check-ignore", "--stdin", "-z"], cwd=root,
                                input=("\0".join(sorted(dirs)) + "\0").encode(), stdout=subprocess.PIPE)
        if result.returncode not in (0, 1):
            result.check_returncode()
        excluded = set(result.stdout.decode().split("\0"))
        for path in resources:
            if path.parent.as_posix() not in excluded:
                yield path.as_posix(), "Resources"


def sources(root, index, paths, scenes):
    """シーン、アドレスの有無を問わない収録グループ、Unity が常に含める素材を起点にする。"""
    selected = [(root / scene).resolve().relative_to(root) for scene in scenes]
    if not selected:
        raise ValueError("ビルド対象のシーンがありません。")
    for scene in selected:
        if scene.suffix != ".unity" or scene.as_posix() not in index.yaml:
            raise ValueError(f"ビルドシーンの Unity Text と .meta を確認してください。{scene}")
        yield scene.as_posix(), "Build Settings"
    folders = {}
    if build.EXPEDITION_BOOTSTRAP in selected:
        assets = {key.encode(): Path(path) for key, path in index.paths.items()}
        for meta in paths:
            if meta.suffix != ".meta":
                continue
            folder = meta.with_suffix("")
            if (root / folder).is_dir() and (root / meta).is_file():
                match = build.GUID.search((root / meta).read_bytes())
                if match:
                    key = match[1].lower()
                    if key in assets:
                        raise ValueError(f"GUID 重複 {folder} / {assets[key]}")
                    assets[key] = folder
        entries = build.included_catalog_entries(assets, root=root, allow_packages=True)
        for group, address, asset, _ in entries:
            path = asset.relative_to(root).as_posix()
            via = f"Addressables {group.stem} / {address or path}"
            if asset.is_dir():
                folders[path + "/"] = via
            else:
                yield path, via
    folders["Assets/StreamingAssets/"] = "StreamingAssets"
    yield from ignored_inclusions(root, folders)
    # 既定で除外される音源・モデルは .meta だけが Git に残る場合がある。
    bodies = {path for path in paths if path.suffix != ".meta"}
    missing = set(index.missing.values())
    bodies.update(Path(name) for name in index.guid.keys() | missing)
    for path in sorted(bodies):
        if path.suffix.lower() in EXCLUDED:
            continue
        name = path.as_posix()
        via = next((why for prefix, why in folders.items() if name.startswith(prefix)), None)
        if "/Resources/" in name and "/Editor/" not in name:
            via = "Resources"
        if via and not (root / path).is_dir():
            if name not in index.guid and name not in missing:
                raise ValueError(f"{via} に含まれる {name} の .meta と GUID を確認してください。")
            yield name, via


def audio_groups(links, seeds, audio):
    """収録起点から依存先をたどる。明示登録済みの依存先は他グループの暗黙同梱に数えない。"""
    owners = defaultdict(set)
    for name, reason in seeds:
        owners[name].add(reason.split(" / ", 1)[0])
    explicit = {name for name, labels in owners.items()
                if any(label.startswith("Addressables ") for label in labels)}
    pending = deque((name, label) for name, labels in owners.items() for label in labels)
    while pending:
        name, label = pending.popleft()
        for target in links.get(name, ()):
            if label in owners[target] or (target in explicit and label.startswith("Addressables ")):
                continue
            owners[target].add(label)
            pending.append((target, label))
    return {clip: sorted(owners[clip]) for clip in audio}


def dependencies(root, index, seeds, candidates):
    links = defaultdict(dict)
    for target, refs in index.refs.items():
        for ref in refs:
            links[ref["file"]].setdefault(target, f'{ref["file"]}:{ref["line"]}')
    for name in index.guid:
        meta = (root / (name + ".meta")).read_bytes()
        for match in build.REFERENCE.finditer(meta):
            guid = match[1].decode().lower()
            target = index.paths.get(guid) or index.missing.get(guid) or index.previous.get(guid)
            if target and target != name:
                if guid in index.paths:
                    links[name].setdefault(target, name + ".meta")
                else:
                    index.unresolved[name].append(("meta", f"{target} (GUID {guid})"))

    via = {}

    def visit(roots):
        pending = deque()
        for name, reason in roots:
            if name not in via:
                via[name] = reason
                pending.append(name)
        while pending:
            for target, source in links[pending.popleft()].items():
                if target not in via:
                    via[target] = source
                    pending.append(target)

    visit(seeds)
    # promote は元の GUID を維持する。候補からだけ到達する依存素材を事前に点検する。
    extra = sorted(set(candidates) - via.keys())
    for name in extra:
        if name not in index.guid or Path(name).name.startswith(build.PLACEHOLDER_FILE_PREFIX):
            raise ValueError(f"候補と .meta を確認してください。{name}")
    visit((name, "交換候補") for name in extra)
    return via, set(extra), links


def inventory(data):
    saved = json.loads(data.decode("utf-8-sig"), object_pairs_hook=unique_fields)
    if not isinstance(saved, dict):
        raise ValueError(f"{INVENTORY} にはパスと GUID の対応を記録してください。")
    for path, guid in saved.items():
        if asset_path(path).as_posix() != path or not isinstance(guid, str) or not re.fullmatch("[0-9a-f]{32}", guid):
            raise ValueError(f"{INVENTORY} のパスまたは GUID が不正です。{path}")
    if len(set(saved.values())) != len(saved):
        raise ValueError(f"{INVENTORY} に重複した GUID があります。")
    return saved


def save(path, before, data):
    out = tempfile.NamedTemporaryFile(dir=path.parent, delete=False)
    temp = Path(out.name)
    try:
        with out:
            out.write(encode(data))
        if (path.read_bytes() if path.exists() else None) != before:
            raise ValueError(f"検査中に {path.name} が更新されました。再実行してください。")
        temp.chmod(path.stat().st_mode & 0o777 if before is not None else 0o644)
        temp.replace(path)
    finally:
        temp.unlink(missing_ok=True)


def inspect(root, scenes, candidates=(), write=False):
    path = file_at(root, INVENTORY)
    before = path.read_bytes() if path.exists() else None
    saved = inventory(before) if before is not None else {}
    rows = DB._validate_asset_manifest(json.loads(file_at(root, MANIFEST).read_text(encoding="utf-8-sig"),
                                                  object_pairs_hook=unique_fields))
    owned = {row.get("placeholder" if row["status"] == "pending" else "path") for row in rows}
    try:
        paths = git_assets(root)
        index = AssetIndex(root, (p for p in paths if p.suffix == ".meta"), saved=saved)
        seeds = list(sources(root, index, paths, scenes))
        via, extra, links = dependencies(root, index, seeds, candidates)
    except subprocess.CalledProcessError as exc:
        raise ValueError("Git の対象ファイルを取得できません。") from exc
    shared = {p.as_posix() for p in paths}
    files, errors, audio = {}, [], {}
    for name in sorted(via):
        for line, missing in index.unresolved.get(name, []):
            source = name + ".meta" if line == "meta" else f"{name}:{line}"
            errors.append(f"参照先が見つかりません。{missing} ← {source}")
        if name in extra:
            continue
        if name not in shared or name not in index.guid:
            errors.append(f"本体と .meta の有無、Git の除外設定を確認してください。{name} ← {via[name]}")
            continue
        is_audio = Path(name).suffix.lower() in AUDIO
        if is_audio:
            audio[name] = index.guid[name]
        for ref in index.refs.get(name, ()):
            local = ref["localId"]
            if local and ref["file"] in via and (local == "8300000") != is_audio:
                errors.append(f"AudioClip の種類か fileID {local} が不正です。{name} ← {ref['file']}:{ref['line']}")
        if name in owned or Path(name).suffix.lower() in EXCLUDED or name.endswith(".unity"):
            continue
        if Path(name).name.startswith(build.PLACEHOLDER_FILE_PREFIX):
            errors.append(f"仮素材は {MANIFEST} に登録してください。{name} ← {via[name]}")
        else:
            files[name] = index.guid[name]
    added = sorted(files.keys() - saved.keys())
    changed = {name: saved[name] for name in files if name in saved and files[name] != saved[name]}
    unused = sorted(saved.keys() - files.keys())
    if write and not errors:
        if encode(files) != before:
            save(path, before, files)
    else:
        errors.extend(f"未登録 {name} ← {via[name]}" for name in added)
        errors.extend(f"GUID 変更 {name} {old} → {files[name]} ← {via[name]}" for name, old in changed.items())
    return dict(files=files, via=via, audio=audio, audioGroups=audio_groups(links, seeds, audio),
                added=added, changed=changed, unused=unused, errors=errors)


def release_errors(root, scenes):
    return inspect(root, scenes)["errors"]


def main(argv=None, *, root=ROOT):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--write", action="store_true", help="一覧を更新。未使用の記録を除く。素材は変更しない")
    parser.add_argument("--candidate", action="append", default=[], help="交換候補の依存素材も点検（複数可）")
    parser.add_argument("--json", action="store_true", help="パス・GUID・参照元を含む全結果")
    args = parser.parse_args(argv)
    report = inspect(root, build.enabled_scenes(root=root), args.candidate, args.write)
    if args.json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        print(f"通常素材 {len(report['files'])} 件、追加 {len(report['added'])} 件、"
              f"GUID 変更 {len(report['changed'])} 件、未使用 {len(report['unused'])} 件")
        print(f"音声 {len(report['audio'])} 件（仮素材・交換済みを含む）")
        for name in report["unused"]:
            print(f"未使用 {name}")
        for error in report["errors"]:
            print(error)
        if args.write and not report["errors"]:
            print(f"{INVENTORY} を同期しました。git diff で確認してください。")
        elif not args.write and (report["added"] or report["changed"] or report["unused"]):
            print("収録内容を確認後、同じ条件で python3 -B tools/cave.py inventory --write を実行してください。")
    return int(bool(report["errors"]))


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError) as exc:
        print(f"収録素材を点検できません。{exc}", file=sys.stderr)
        sys.exit(2)
