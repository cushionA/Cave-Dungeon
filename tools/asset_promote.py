"""登録済みの仮素材を全参照先で交換する。初回はプレビューし、内容が一致する予定だけを反映する。"""

import argparse
from hashlib import sha256
import importlib.util
import json
import math
import os
from pathlib import Path
import re
import sys
import tempfile

import asset_impact
from check_authoring import REF, records, ref
from check_build_placeholders import PLACEHOLDER, PLACEHOLDER_FILE_PREFIX as PREFIX, REFERENCE
from check_expedition_scenes import field, rows as array_rows
from check_ui import included_addresses

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = "designs/asset-manifest.json"
JOURNAL = Path("Library/CavePromotions")
TYPES = {".anim": ("Animation", "AnimationClip", "74", "7400000"),
         ".mat": ("Material", "Material", "21", "2100000"),
         ".prefab": ("Prefab", "Prefab", "", None)}
SPEC = importlib.util.spec_from_file_location("feature_db", Path(__file__).with_name("feature-db.py"))
DB = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(DB)


class IncompleteRollback(ValueError):
    """外部変更により当該 ticket の復旧が完了していない。"""


def digest(data):
    return sha256(data).hexdigest()


def encode(data):
    return (json.dumps(data, ensure_ascii=False, indent=2) + "\n").encode()


def unique_fields(pairs):
    obj = dict(pairs)
    if len(obj) != len(pairs):
        raise ValueError("台帳に重複したキーがあります。")
    return obj


def file_at(root, name):
    path = root / name
    if path.resolve() != path or path.is_symlink() or (path.exists() and not path.is_file()):
        raise ValueError(f"通常のファイルを指定してください。{name}")
    return path


def asset_path(name):
    path = Path(name)
    if (not path.parts or path.parts[0] != "Assets" or "\\" in path.as_posix() or ":" in path.as_posix()
            or any(part.startswith(".") for part in path.parts)):
        raise ValueError(f"Assets/ 以下のプロジェクト相対パスを指定してください。{name}")
    return path


def destination(source):
    if source.suffix not in TYPES or not source.stem.startswith(PREFIX):
        raise ValueError("対応する PLACEHOLDER_ 付きファイルを指定してください。")
    path = asset_path(source.with_name(source.name.removeprefix(PREFIX)))
    if path.suffix != source.suffix or not re.fullmatch(r"[\w-]+", path.stem) or path.stem.startswith(PREFIX):
        raise ValueError(f"移動先の名前を確認してください。{path}")
    return path


def check_destination(root, dest):
    names = {dest.name.casefold(), dest.name.casefold() + ".meta"}
    if any(p.name.casefold() in names for p in (root / dest).parent.iterdir()):
        raise ValueError(f"{dest} または .meta が既に存在します。")


def native(data, meta, path):
    _, kind, type_id, local = TYPES[path.suffix]
    text = data.decode("utf-8-sig").replace("\r\n", "\n")
    docs = list(records(text))
    main = [d for d in docs if d.kind == kind and not d.stripped]
    importer = meta.decode("utf-8-sig")
    if (len(main) != 1 or main[0].id != local or f"--- !u!{type_id} &{local}\n{kind}:\n" not in text
            or not re.search(r"^NativeFormatImporter:\s*$", importer, re.M)
            or not re.search(rf"^  mainObjectFileID: {local}\s*$", importer, re.M)):
        raise ValueError(f"{path} の型、主オブジェクト、fileID {local} または .meta が一致しません。")
    others = [d for d in docs if d != main[0]]
    if others and (kind != "Material" or len(others) != 1 or others[0].id in ("0", local)
                   or others[0].fields.get("m_EditorClassIdentifier") !=
                   "Unity.RenderPipelines.Universal.Editor::UnityEditor.Rendering.Universal.AssetVersion"):
        raise ValueError(f"{path} は複数のサブアセットを含むため対象外です。")
    if not main[0].fields.get("m_Name") or len(re.findall(r"^  m_Name:", main[0].text, re.M)) != 1:
        raise ValueError(f"{path} の名前を確認してください。")
    if not main[0].fields.get("serializedVersion") or re.search(r": *[+-]?\.?nan\b", main[0].text, re.I):
        raise ValueError(f"{path} の形式と値を確認してください。")
    return text, main[0]


def animation_contract(doc):
    values = dict(re.findall(r"^    (m_StartTime|m_StopTime|m_LoopTime): (.*)$", doc.text, re.M))
    # Transform の曲線では属性名が配列名に含まれる。同じ path の重複も保存する。
    transforms = sorted((kind, field(row, "path"))
                        for kind in ("m_RotationCurves", "m_CompressedRotationCurves", "m_EulerCurves",
                                     "m_PositionCurves", "m_ScaleCurves")
                        for row in array_rows(doc.text, kind))
    channels = []
    for kind in ("m_FloatCurves", "m_PPtrCurves", "m_EditorCurves", "m_EulerEditorCurves"):
        for row in array_rows(doc.text, kind):
            script = field(row, "script") or "{fileID: 0}"
            if not REF.fullmatch(script):
                raise ValueError(f"{kind} のスクリプト参照を確認してください。")
            channels.append((kind, field(row, "path"), field(row, "attribute"), field(row, "classID"), *ref(script)))
    paths = sorted({binding[1] for binding in transforms + channels})
    start = float(values.get("m_StartTime", "nan"))
    stop = float(values.get("m_StopTime", "nan"))
    rate = float(doc.fields.get("m_SampleRate", "nan"))
    if (doc.fields.get("m_Legacy") != "0" or doc.fields.get("m_Events") != "[]"
            or not paths or not re.search(r"^      - (?:serializedVersion|time):", doc.text, re.M)
            or not all(math.isfinite(v) for v in (start, stop, rate)) or stop <= start or rate <= 0
            or values.get("m_LoopTime") not in ("0", "1")):
        raise ValueError("Legacy、イベント付き、空や時間情報の不正な Clip は対象外です。")
    return dict(start=start, stop=stop, loop=values["m_LoopTime"], paths=paths,
                transforms=transforms, channels=sorted(channels))


def check_textures(root, material, index):
    for value in re.findall(r"^ +m_Texture: *(.*)$", material.text, re.M):
        if value == "{fileID: 0}":
            continue
        local, guid = ref(value)
        path = Path(index.paths.get(guid, ""))
        if not guid or local == "0" or path.suffix.lower() in {
                ".unity", ".prefab", ".cs", ".mat", ".shader", ".shadergraph", ".anim", ".playable",
                ".controller", ".overridecontroller", ".signal", ".mask", ".wav", ".ogg", ".mp3"}:
            raise ValueError(f"Material の m_Texture にテクスチャを指定してください。{path} {value}")
        if path.suffix == ".asset":
            data = (root / path).read_bytes()
            if data.startswith(b"%YAML"):
                types = {"Texture2D", "Texture3D", "Texture2DArray", "Cubemap", "CubemapArray",
                         "RenderTexture", "CustomRenderTexture", "SparseTexture"}
                if not any(d.id == local and d.kind in types for d in records(data.decode().replace("\r\n", "\n"))):
                    raise ValueError(f"m_Texture の型または fileID が不一致です。{path} {local}")


def contents(root, old, candidate, dest, index, uses):
    if old.suffix == ".prefab":
        if any("PrefabImporter:" not in (root / (str(p) + ".meta")).read_text() for p in (old, candidate)):
            raise ValueError("PrefabImporter を確認してください。")
        from visual_promote import replacement
        return replacement(root, old, candidate, dest, uses), {}
    (text, source), (_, proposed) = [
        native((root / p).read_bytes(), (root / (str(p) + ".meta")).read_bytes(), p)
        for p in (old, candidate)]
    if source.fields.get("serializedVersion") != proposed.fields.get("serializedVersion"):
        raise ValueError("Unity のシリアライズ形式が異なります。")
    if old.suffix == ".anim":
        info = animation_contract(source)
        if info != animation_contract(proposed):
            raise ValueError("Clip のパス・チャンネル・時間・ループが一致しません。")
    else:
        before = source.fields.get("m_Shader")
        after = proposed.fields.get("m_Shader", "")
        shader_id, shader = ref(after)
        if (not shader or shader_id == "0" or (after != before and
                not index.paths.get(shader, "").endswith((".shader", ".shadergraph")))
                or proposed.fields.get("m_Parent") != "{fileID: 0}"
                or "m_SavedProperties" not in proposed.fields):
            raise ValueError("候補の Shader または Material の継承設定を確認してください。")
        check_textures(root, proposed, index)
        info = dict(shaderBefore=before, shaderAfter=after)
    for match in REF.finditer(proposed.text):
        local, guid = ref(match[0])
        if local != "0" and (not guid or (guid not in index.paths and match[0] not in source.text)
                            or index.paths.get(guid) in (old.as_posix(), candidate.as_posix())
                            or Path(index.paths.get(guid, "")).name.startswith(PREFIX)):
            raise ValueError(f"候補の外部参照を解決できません。{match[0]}")
    # URP が付ける非表示の AssetVersion と元の local ID はそのまま残す。
    def rename(doc):
        return re.sub(r"^  m_Name:.*$", "  m_Name: " + dest.stem, doc.text, flags=re.M)
    body = rename(proposed)
    if body.strip() == rename(source).strip():
        raise ValueError("名前だけを変更して仮素材を完了にはできません。")
    # 次の文書（URP AssetVersion など）のヘッダーを必ず行頭に保つ。
    if source.text.endswith("\n") and not body.endswith("\n"):
        body += "\n"
    updated = text.replace(source.text, body, 1)
    if [(doc.kind, doc.id) for doc in records(text)] != [(doc.kind, doc.id) for doc in records(updated)]:
        raise ValueError("差し替え後の Unity Text の文書境界または fileID が一致しません。")
    return updated.encode(), info


def target_property(path, target, local, guid):
    """台帳の代表欄を照合する。同一ファイルの別欄だけに存在する場合は完了にしない。"""
    docs = list(records(path.read_text(encoding="utf-8-sig")))
    names = {d.id: d.fields.get("m_Name", "") for d in docs if d.kind == "GameObject"}
    transforms = {d.id: d.owner for d in docs if d.kind == "Transform"}
    parents = {d.owner: transforms.get(ref(d.fields.get("m_Father", ""))[0]) for d in docs if d.id in transforms}

    def hierarchy(doc):
        if doc.owner == "0":
            return doc.fields.get("m_Name")
        result, seen, owner = [], set(), doc.owner
        while owner:
            if owner not in names or owner in seen:
                return None
            seen.add(owner)
            result.append(names[owner])
            owner = parents.get(owner)
        return "/".join(reversed(result))

    matches = [d for d in docs if not d.stripped and d.kind == target.get("component")
               and hierarchy(d) == target.get("object")]
    if len(matches) != 1:
        raise ValueError(f"{path} で対象の物体とコンポーネントが一意に決まりません。{target}")
    body = matches[0].text
    prop = target.get("property", "")
    if prop == "m_Materials":
        found = [i for i, row in enumerate(array_rows(body, prop)) if ref(row.strip()) == (local, guid)]
        if len(found) == 1:
            return f"{prop}.Array.data[{found[0]}]"
        raise ValueError(f"{path} で対象のマテリアル欄が一意に決まりません。")
    field, indent = prop, 2
    if match := re.fullmatch(r"(\w+)\.Array\.data\[(\d+)\]\.(.+)", prop):
        items = list(array_rows(body, match[1]))
        if int(match[2]) >= len(items):
            raise ValueError(f"{path} の {prop} が配列範囲外です。")
        body, field, indent = items[int(match[2])], match[3], 4
    keys = field.split(".")
    for key in keys[:-1]:
        blocks = re.findall(rf"^{' '*indent}{re.escape(key)}: *\n((?:{' '*(indent+2)}.*\n?)*)", body, re.M)
        body = blocks[0] if len(blocks) == 1 else ""
        indent += 2
    values = re.findall(rf"^{' '*indent}{re.escape(keys[-1])}: (.*)$", body, re.M)
    if len(values) != 1 or ref(values[0]) != (local, guid):
        raise ValueError(f"{path} の {prop} に元の参照がありません。")
    return prop


def metadata_hash(data, meta):
    return digest(sha256(data).digest() + sha256(meta).digest())


def catalog(root, old, guid):
    errors = []
    if old.suffix == ".prefab":
        import check_combat_assets as combat
        groups, included, registered = combat.catalog(root, errors)
        if len(groups[guid]) != 1:
            raise ValueError(f"{old} の戦闘用グループが一意に決まりません。")
        group, _, assigned, schemas = groups[guid][0]
        if combat.LABEL not in assigned or combat.LABEL not in registered:
            raise ValueError(f"{group} と LabelTable に {combat.LABEL} を登録してください。")
        if len(schemas) != 1:
            raise ValueError(f"{group} の BundledAssetGroupSchema を確認してください。")
        for key in ("m_IncludeInBuild", "m_IncludeAddressInCatalog", "m_IncludeGUIDInCatalog", "m_IncludeLabelsInCatalog"):
            if field(schemas[0], key) != "1":
                raise ValueError(f"{group} の {key} を有効にしてください。")
    else:
        included = included_addresses(root, errors)
    if errors:
        raise ValueError("\n".join(errors))
    return included


def prepare(root, asset_id, candidate):
    original = file_at(root, MANIFEST).read_bytes()
    rows = json.loads(original.decode("utf-8-sig"), object_pairs_hook=unique_fields)
    DB._validate_asset_manifest(rows)
    row = next((r for r in rows if r["id"] == asset_id), None)
    if not row or row["status"] != "pending" or not row.get("placeholder") or row.get("path"):
        raise ValueError("仮ファイルがあり、未配置の台帳 ID を一つ指定してください。")
    old, candidate = asset_path(row["placeholder"]), asset_path(candidate)
    dest = destination(old)
    kind, _, _, local = TYPES[old.suffix]
    if row["type"] != kind or old.suffix != candidate.suffix or candidate.name.startswith(PREFIX):
        raise ValueError("台帳の種類と同じ形式の本番候補を指定してください。")
    check_destination(root, dest)
    for p in [old, candidate]:
        for name in [p, str(p) + ".meta"]:
            if not file_at(root, name).is_file():
                raise ValueError(f"{name} が見つかりません。")
    if PLACEHOLDER.search((root / candidate).read_bytes()):
        raise ValueError("候補に仮素材の名前が残っています。")
    metas = (asset_impact.project_files() if root == asset_impact.ROOT else
             [p.relative_to(root) for p in (root / "Assets").rglob("*.meta")])
    index = asset_impact.AssetIndex(root, metas)
    hit = asset_impact.report(index, rows, row)
    address = hit["addresses"]
    included = catalog(root, old, hit["guid"])
    if (not hit["guid"] or candidate.as_posix() not in index.guid or len(address) != 1
            or not address[0]["address"] or included[address[0]["address"]] != [hit["guid"]]):
        raise ValueError("一意で有効な直接登録、GUID、グループとスキーマ、Git 管理範囲を確認してください。")
    if hit["dependentIds"] or any(dest.as_posix() in [item.get("path"), item.get("placeholder"),
                                                     item.get("target", {}).get("file")] for item in rows):
        raise ValueError(f"台帳の依存先または移動先の競合を確認してください。{hit['dependentIds']}")
    for path in index.guid:
        if path.endswith((".cs", ".uxml", ".uss", ".tss")) and old.name.encode() in (root / path).read_bytes():
            raise ValueError(f"{path} に旧ファイル名 {old.name} があります。先に読込先を調整してください。")
    refs = hit["references"]
    if local and any(r["localId"] not in (local, None) for r in refs):
        raise ValueError("参照元の fileID が主オブジェクトと異なります。")
    target = row.get("target")
    if (not local and target) or (local and refs and not target):
        raise ValueError("対象欄のない直接登録 Prefab または代表欄の確認可能な Clip・Material を指定してください。")
    tracked = {candidate.as_posix(), *(r["file"] for r in refs)}
    tracked.update(p for p, uses in index.refs.items() if any(r["file"] == candidate.as_posix() for r in uses))
    tracked.update(p for p in index.guid if p.startswith("Assets/AddressableAssetsData/") and p.endswith(".asset"))
    watch = {p: asset_impact.fingerprint(file_at(root, p)) for p in sorted(tracked)}
    source = (root / old).read_bytes()
    meta = (root / (str(old) + ".meta")).read_bytes()
    result, info = contents(root, old, candidate, dest, index, refs)
    if not result.startswith(b"%YAML") or PLACEHOLDER.search(result) or result == source:
        raise ValueError("Unity Text の本番素材になっていません。")
    row.update(path=dest.as_posix(), status="placed")
    if target:
        file = asset_path(target.get("file", ""))
        if not any(r["file"] == file.as_posix() and r["localId"] == local for r in refs):
            raise ValueError("台帳の代表欄から仮素材への参照が見つかりません。")
        target["property"] = target_property(file_at(root, file), target, local, hit["guid"])
        row["binding"] = dict(guid=hit["guid"], localId=int(local), assetHash=metadata_hash(result, meta),
                              targetHash=watch[file.as_posix()])
    normalized = DB._validate_asset_manifest(rows)
    updated = encode([new if new["id"] == asset_id else old_row for old_row, new in zip(rows, normalized)])
    summary = dict(id=asset_id, source=old.as_posix(), candidate=candidate.as_posix(), destination=dest.as_posix(),
                   guid=hit["guid"], localId=local, addresses=address, references=refs, scenes=hit["scenes"],
                   target=target, details=info, binding="binding" in row)
    return dict(project=str(root), summary=summary, watch=watch,
                before=source.decode(), after=result.decode(), meta=meta.decode(),
                manifest=original.decode(), updated=updated.decode())


def change(path, old, new):
    """同じディレクトリで準備し、新規ファイルの発行時は既存ファイルを上書きしない。"""
    def check():
        if path.resolve() != path or path.is_symlink() or (path.read_bytes() if path.exists() else None) != old:
            raise ValueError(f"同時変更があります。{path}")
    if new is None:
        check()
        path.unlink()
        return
    with tempfile.NamedTemporaryFile(dir=path.parent, prefix=".promote-", delete=False) as stream:
        temp = Path(stream.name)
        try:
            stream.write(new)
            stream.flush()
            os.fsync(stream.fileno())
            stream.close()
            check()
            if old is None:
                os.link(temp, path)
            else:
                os.replace(temp, path)
        finally:
            temp.unlink(missing_ok=True)


def verify_editor(root):
    if (root / "Temp/UnityLockfile").exists():
        raise ValueError("Unity を閉じてから適用または復元してください。")


def check_visual_uses(root, summary):
    from visual_promote import check_references
    # 中断直後は元と移動先の .meta が両方ある場合や、新しい参照元にまだ .meta がない場合もある。
    # 自身の .meta を除き、対象 GUID をファイルから直接探す。
    own = {summary[key] + ".meta" for key in ("source", "destination")}
    guid = summary["guid"].encode()
    uses = []
    for path in (root / "Assets").rglob("*"):
        name = path.relative_to(root).as_posix()
        if name in own or not path.is_file():
            continue
        # 交換前と同じ基準で拡張子を問わず Unity Text を探す。取り込み設定にはヘッダーがない。
        raw = path.read_bytes() if path.suffix == ".meta" else asset_impact.yaml_bytes(path)
        if guid not in raw.lower():
            continue
        for match in REFERENCE.finditer(raw):
            if match[1].lower() == guid:
                uses.append(dict(file=name, line=raw.count(b"\n", 0, match.start()) + 1, localId=None))
    check_references(root, summary["guid"], uses)


def commit(root, data, ticket, undo=False):
    summary = data["summary"]
    src = asset_path(summary["source"])
    dest = destination(src)
    if data["project"] != str(root) or summary["destination"] != dest.as_posix() or digest(encode(data)) != ticket:
        raise ValueError("予定の内容または作業場所が異なります。")
    meta = data["meta"].encode()
    updates = [(dest, None, data["after"].encode()), (str(dest) + ".meta", None, meta),
               (src, data["before"].encode(), None), (str(src) + ".meta", meta, None),
               (MANIFEST, data["manifest"].encode(), data["updated"].encode())]
    if undo:
        updates = [(p, new, old) for p, old, new in reversed(updates)]
    verify_editor(root)
    folder = root / JOURNAL
    if folder.resolve() != folder:
        raise ValueError("復旧データの保存先にリンクがあります。")
    folder.mkdir(parents=True, exist_ok=True)
    lock = folder / "writing.lock"
    lock.touch(exist_ok=False)
    try:
        return transact(root, data, ticket, undo, updates)
    finally:
        lock.unlink(missing_ok=True)


def transact(root, data, ticket, undo, updates):
    def verify():
        verify_editor(root)
        if data["summary"]["source"].endswith(".prefab"):
            check_visual_uses(root, data["summary"])
        if not undo:
            for name, expected in data["watch"].items():
                if asset_impact.fingerprint(file_at(root, name)) != expected:
                    raise ValueError(f"参照元、候補または登録内容が変更されました。{name}")
    verify()
    pending = []
    for name, old, new in updates:
        path = file_at(root, name)
        current = path.read_bytes() if path.exists() else None
        if undo and current == new:
            continue  # 強制終了時にまだ触っていないファイル
        if current != old:
            raise ValueError(f"予定以外の変更があります。{path}")
        pending.append((path, old, new))
    if not undo:
        archive = file_at(root, JOURNAL / (ticket + ".json"))
        if not archive.exists():
            change(archive, None, encode(data))
        if digest(archive.read_bytes()) != ticket:
            raise ValueError("復旧データが一致しません。")
        check_destination(root, Path(data["summary"]["destination"]))
    written = []
    try:
        for path, old, new in pending:
            verify_editor(root)
            change(path, old, new)
            written.append((path, old, new))
        verify()
        for path, _, new in written:
            if path.is_symlink() or (path.read_bytes() if path.exists() else None) != new:
                raise ValueError(f"書き込み後に別の変更を検出しました。{path}")
    except (ValueError, OSError) as exc:
        conflicts = []
        for path, old, new in reversed(written):
            try:
                change(path, new, old)
            except (ValueError, OSError):
                conflicts.append(str(path))
        if conflicts:
            raise IncompleteRollback(f"{exc} 自動復元できません。{conflicts} 復旧番号 {ticket}") from exc
        raise
    return dict(data["summary"], ticket=ticket, applied=not undo, restored=undo)


def execute(root, asset_id, candidate, ticket=None):
    root = Path(root).resolve()
    if ticket is not None:
        verify_editor(root)
    data = prepare(root, asset_id, candidate)
    expected = digest(encode(data))
    if ticket is None:
        return dict(data["summary"], ticket=expected, applied=False, restored=False)
    if ticket != expected:
        raise ValueError("予定が一致しません。変更を確認してから再度プレビューしてください。")
    return commit(root, data, ticket)


def restore(root, ticket):
    root = Path(root).resolve()
    if not re.fullmatch("[0-9a-f]{64}", ticket):
        raise ValueError("正しい復旧番号を指定してください。")
    raw = file_at(root, JOURNAL / (ticket + ".json")).read_bytes()
    if digest(raw) != ticket:
        raise ValueError("復旧データが変更されています。")
    return commit(root, json.loads(raw), ticket, undo=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("id", nargs="?", help="台帳の pending ID")
    parser.add_argument("candidate", nargs="?", type=Path, help="本番候補の Assets/ 以下のパス")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--apply", metavar="TICKET", help="予定を再照合して反映する")
    mode.add_argument("--restore", metavar="TICKET", help="元のファイルと台帳を復元する")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)
    if ((args.restore is not None and (args.id or args.candidate))
            or (args.restore is None and not (args.id and args.candidate))):
        parser.error("ID と本番候補、または --restore TICKET を指定してください。")
    try:
        result = (restore(ROOT, args.restore) if args.restore is not None else
                  execute(ROOT, args.id, args.candidate, args.apply))
    except (ValueError, OSError, KeyError, RuntimeError) as exc:
        if args.json:
            print(json.dumps(dict(error=str(exc)), ensure_ascii=False))
        else:
            print(str(exc), file=sys.stderr)
        return 1
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
    else:
        action = "復元済み" if result["restored"] else "適用済み" if result["applied"] else "予定（変更なし）"
        print(action, result["id"], result["source"], "→", result["destination"])
        print("候補", result["candidate"], "GUID", result["guid"], "fileID", result["localId"])
        print(result["addresses"][0], result["details"])
        print("全参照", len(result["references"]), "シーン候補", len(result["scenes"]), "代表欄", result["target"])
        print("ticket", result["ticket"])
        if args.apply or args.restore:
            print("SQLite 同期用コマンド", "python3 -B tools/feature-db.py resync-asset", result["id"])
    return 0


if __name__ == "__main__":
    sys.exit(main())
