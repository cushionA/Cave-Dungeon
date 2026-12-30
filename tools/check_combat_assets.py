"""戦闘で先読みする Prefab の AssetReference とビルド対象の Addressables を照合する。"""

import argparse
from collections import defaultdict
import json
from pathlib import Path
import re

from check_authoring import FOLDERS, OVERRIDE, records, ref, scalar
from check_build_placeholders import GUID
from check_expedition_scenes import field, rows
from check_ui import LINK, guid, included_addresses, read

ROOT = Path(__file__).resolve().parents[1]
FIELDS = ("prefabReference", "visualPrefabReference", "projectilePrefabReference",
          "hitEffectReference", "effectPrefabReference")
DIRECT = re.compile(r"^ +(?:- )?(\w+): *\n +m_AssetGUID: *(.*)$", re.M)
LABEL = "combat-presentation"
PROJECTILE = "projectile-visual"
SENTINEL = "combat/summon/cave-sentinel-body"


def deployment_rows(doc):
    # 召喚は SpeciesPrefab.prefab に直接割り当てられる。ボスの _directPrefab は NonSerialized。
    boss = doc.kind == "BossEncounter3D"
    name = "phaseAddSpawners" if boss else "speciesPrefabs"
    offset = 0
    for row in rows(doc.text, name):
        start = doc.text.index(row, offset)
        offset = start + len(row)
        line = doc.line + doc.text.count("\n", 0, start)
        species = field(row, "speciesId") if not boss else ""
        found = set()
        indented = "    " + row
        for match in DIRECT.finditer(indented):
            role, value = match[1], scalar(match[2])
            if value and role in ("prefabReference", "visualPrefabReference"):
                found.add(role)
                yield line + indented.count("\n", 0, match.start(2)), role, value, species
        if "prefabReference" not in found and (boss or ref(field(row, "prefab"))[0] == "0"):
            yield line, "prefabReference", "", species
        if (species == "cave-sentinel" and "visualPrefabReference" not in found
                and ref(field(row, "visualPrefab"))[0] == "0"):
            yield line, "visualPrefabReference", "", species


def uses(path, text):
    if not text.startswith("%YAML") or not any(k in text for k in ("m_AssetGUID", "speciesPrefabs:", "phaseAddSpawners:")):
        return
    for doc in records(text):
        if doc.stripped:
            continue
        deployment = doc.kind in ("ExpeditionSummonDeployment3D", "BossEncounter3D")
        if deployment:
            for line, role, value, species in deployment_rows(doc):
                yield path, line, role, value, doc.kind == "BossEncounter3D", species
        for match in DIRECT.finditer(doc.text):
            role, value = match[1], scalar(match[2])
            if not value or role not in FIELDS:
                continue
            if deployment and role in ("prefabReference", "visualPrefabReference"):
                continue
            if role == "projectilePrefabReference" and re.search(r"^    hasProjectile: 0 *$", doc.text, re.M):
                continue
            yield path, doc.line + doc.text.count("\n", 0, match.start(2)), role, value, doc.kind == "BossEncounter3D", ""
        if doc.kind == "PrefabInstance":
            changes = list(OVERRIDE.finditer(doc.text))
            # 未上書きの prefab は元の Prefab から引き継ぐ可能性がある。
            cleared = {(m[1], m[2], scalar(m[3])) for m in changes if ref(m[5])[0] == "0"}
            for match in changes:
                prop, value = scalar(match[3]), scalar(match[4])
                parts = prop.split(".")
                if len(parts) < 2 or parts[-1] != "m_AssetGUID" or parts[-2] not in FIELDS:
                    continue
                boss = "phaseAddSpawners" in parts
                direct = (match[1], match[2], ".".join(parts[:-2] + ["prefab"]))
                if value or (parts[-2] == "prefabReference" and (boss or ("speciesPrefabs" in parts and direct in cleared))):
                    yield path, doc.line + doc.text.count("\n", 0, match.start(4)), parts[-2], value, boss, ""


def links(text, field_name):
    block = re.search(rf"^{field_name}: *\n((?: +- .*\n?)*)", text, re.M)
    if block:
        for match in LINK.finditer(block[1]):
            if "{fileID: 11400000," in match[0]:
                yield match[1]


def labels(text, field_name):
    block = re.search(rf"^{field_name}: *\n((?:    - .*\n?)*)", text, re.M)
    return {scalar(line[6:]) for line in block[1].splitlines()} if block else set()


def catalog(root, errors):
    # UI 列挙と同じアドレス収録判定に加えて、このグループ自身の GUID・ラベル設定が必要。
    addresses = included_addresses(root, errors)
    folder = root / "Assets/AddressableAssetsData"
    assets = {key: path for path in folder.rglob("*.asset") if (key := guid(path))}
    settings = read(folder / "AddressableAssetSettings.asset")
    registered = labels(settings, r"  m_LabelTable: *\n    m_LabelNames")
    entries = defaultdict(list)
    for key in links(settings, "  m_GroupAssets"):
        if key not in assets:
            continue
        group = read(assets[key])
        schemas = []
        for schema_key in links(group, r"  m_SchemaSet: *\n    m_Schemas"):
            if schema_key not in assets:
                continue
            schema = read(assets[schema_key])
            if ref(field(schema, "m_Group")) == ("11400000", key) and field(schema, "m_IncludeInBuild"):
                schemas.append(schema)
        for row in rows(group, "m_SerializeEntries"):
            entries[field(row, "m_GUID")].append((assets[key].relative_to(root).as_posix(), field(row, "m_Address"),
                                                  labels(row, "    m_SerializedLabels"), schemas))
    return entries, addresses, registered


def actor_components(path, prefabs, scripts, stack=()):
    """派生元もたどり、Actor と Controller の種類・ID・所属ルート・有効状態を返す。"""
    if path in stack:
        raise ValueError(f"Prefab の循環参照 {path}")
    docs = list(records(read(path), scripts))
    roots = {d.owner for d in docs if d.kind == "Transform" and d.fields.get("m_Father") == "{fileID: 0}"}
    for doc in docs:
        if doc.stripped:
            continue
        if doc.kind in ("CharacterActor3D", "CharacterController"):
            owner = doc.owner if doc.owner in roots else None
            if doc.kind == "CharacterActor3D":
                script_id, key = ref(doc.fields.get("m_Script", ""))
                if script_id != "11500000" or key not in scripts:
                    owner = None
            yield doc.kind, doc.id, owner, doc.fields.get("m_Enabled") == "1"
        if doc.kind != "PrefabInstance":
            continue
        source = ref(doc.fields.get("m_SourcePrefab", ""))[1]
        if source not in prefabs:
            continue
        removed = set(links_removed(doc.text, source))
        enabled = {m[1]: m[4] == "1" for m in OVERRIDE.finditer(doc.text)
                   if m[2] == source and scalar(m[3]) == "m_Enabled"}
        root = re.search(r"^    m_TransformParent: \{fileID: 0\}", doc.text, re.M)
        for kind, component, owner, active in actor_components(prefabs[source], prefabs, scripts, (*stack, path)):
            if component not in removed:
                # 同じ派生先の local ID 計算を master_data.ai_components でも行っている。
                local = str((int(doc.id) ^ int(component)) & ((1 << 63) - 1))
                yield kind, local, owner if root else None, enabled.get(component, active)


def links_removed(text, source):
    block = re.search(r"^    m_RemovedComponents: *\n((?:    - .*\n?)*)", text, re.M)
    if block:
        for line in block[1].splitlines():
            component, owner = ref(line[6:])
            if owner == source:
                yield component


def visual_errors(path, sentinel, assets):
    """番人は Body を動かし、工兵の静止モデルでは本体側の Animator と発射点を使う。"""
    docs = list(records(read(path), assets))
    objects = {d.id: d for d in docs if d.kind == "GameObject" and not d.stripped}
    attached = {(d.id, ref(row.removeprefix("component: ").strip())[0])
                for d in objects.values() for row in rows(d.text, "m_Component")}
    parts = [d for d in docs if (d.owner, d.id) in attached]
    children = defaultdict(list)
    for d in parts:
        if d.kind == "Transform":
            children[d.fields.get("m_Father")].append(d)
    # 派生元や入れ子の描画を含む構成は Unity で展開して確認する。
    nested = any(d.kind == "PrefabInstance" for d in docs)
    roots = children["{fileID: 0}"]
    if len(roots) != 1:
        if not nested or sentinel:
            yield "外見のルート Transform を一つ指定してください。"
        return
    root = body = roots[0]

    def below(node):
        return children[f"{{fileID: {node.id}}}"]

    def active(node):
        return objects[node.owner].fields.get("m_IsActive") == "1"

    if sentinel:
        for kind in ("Animator", "CharacterAnimationController"):
            matches = [d for d in parts if d.owner == root.owner and d.kind == kind]
            if len(matches) != 1 or matches[0].fields.get("m_Enabled") != "1":
                yield f"番人のルートに有効な {kind} を一つ配置してください。"
                continue
            if kind == "Animator":
                local, key = ref(matches[0].fields.get("m_Controller", ""))
                controller = assets.get(key)
                if (not controller or controller.suffix not in (".controller", ".overrideController")
                        or not any(d.id == local and d.kind in ("AnimatorController", "AnimatorOverrideController")
                                   for d in records(read(controller)))):
                    yield "Animator の m_Controller の GUID と fileID を確認してください。"
            else:
                local, key = ref(matches[0].fields.get("m_Script", ""))
                if local != "11500000" or key not in assets or assets[key].name != kind + ".cs":
                    yield f"{kind} の m_Script を確認してください。"
        for name in ("ShotAnchor", "Body"):
            matches = [t for t in below(root) if objects[t.owner].fields.get("m_Name") == name]
            if len(matches) != 1 or not active(matches[0]):
                yield f"番人のルート直下に有効な {name} を一つ配置してください。"
            elif name == "Body":
                body = matches[0]

    # 召喚時にルートは SetActive(true) になる。非表示の子や別の枝は描画に数えない。
    pending = [(body, True)]
    visible, bones = {}, set()
    while pending:
        node, enabled = pending.pop()
        if node.owner in visible:
            yield "外見の Transform が重複しています。"
            return
        visible[node.owner] = enabled
        bones.add((node.id, ""))
        pending.extend((child, enabled and active(child)) for child in below(node))

    def assigned(value, kind):
        local, key = ref(value.strip())
        if local == "0":
            return False
        if key in ("0000000000000000e000000000000000", "0000000000000000f000000000000000"):
            return True  # Unity 組み込み
        asset = assets.get(key)
        if not asset:
            return False
        if asset.suffix == ".mat":
            return kind == "Material" and local == "2100000"
        # FBX や minekit 内のサブアセット ID はインポート後の Unity で確認する。
        return asset.suffix not in (".prefab", ".unity", ".controller", ".cs", ".anim")

    filters = {d.owner: d for d in parts if d.kind == "MeshFilter"}
    found = False
    for renderer in parts:
        if renderer.kind not in ("MeshRenderer", "SkinnedMeshRenderer") or renderer.owner not in visible:
            continue
        label = f"{renderer.line} 行 {objects[renderer.owner].fields.get('m_Name')} {renderer.kind}"
        if (not visible[renderer.owner] or renderer.fields.get("m_Enabled") != "1"
                or renderer.fields.get("m_ForceRenderingOff") == "1"):
            if sentinel:
                yield f"{label} を有効にしてください。"
            continue
        found = True
        mesh = filters.get(renderer.owner) if renderer.kind == "MeshRenderer" else renderer
        if not mesh or not assigned(mesh.fields.get("m_Mesh", ""), "Mesh"):
            yield f"{label} の {'MeshFilter.' if mesh is not renderer else ''}m_Mesh を確認してください。"
        materials = list(rows(renderer.text, "m_Materials"))
        if not materials or not all(assigned(value, "Material") for value in materials):
            yield f"{label} の m_Materials に有効な材質を指定してください。"
        if renderer.kind == "SkinnedMeshRenderer":
            if ref(renderer.fields.get("m_RootBone", "")) not in bones:
                yield f"{label} の m_RootBone に外見内の Transform を指定してください。"
            slots = list(rows(renderer.text, "m_Bones"))
            if not slots or not all(ref(value.strip()) in bones for value in slots):
                yield f"{label} の m_Bones を外見内の Transform に接続してください。"
    if not found and (sentinel or not nested):
        yield "Body またはその子に有効な MeshRenderer または SkinnedMeshRenderer が必要です。"


def asset_paths(root):
    assets = {}
    duplicates = set()
    for meta in (root / "Assets").rglob("*.meta"):
        path = meta.with_suffix("")
        if path.is_file() and (match := GUID.search(meta.read_bytes())):
            key = match[1].decode().lower()
            if key in assets:
                duplicates.add(key)
            assets[key] = path
    for key in duplicates:
        del assets[key]
    return assets


def check(root=ROOT):
    errors = []
    result = []
    entries, addresses, registered = catalog(root, errors)
    assets = asset_paths(root)
    prefabs = {key: path for key, path in assets.items() if path.suffix == ".prefab"}
    script = root / "Assets/MyAsset/Runtime/Character/CharacterActor3D.cs"
    scripts = {guid(script): script} if script.is_file() else {}
    cached = {}
    checked_visuals = set()
    references = (use for folder in FOLDERS for file in sorted((root / folder).rglob("*"))
                  if file.suffix in (".asset", ".unity", ".prefab") and file.is_file()
                  for use in uses(file.relative_to(root).as_posix(), read(file)))
    for path, line, role, key, boss, species in references:
        prefix = f"{path}:{line} {role} {key}"
        row = dict(path=path, line=line, field=role, guid=key)
        result.append(row)
        if not key and role == "visualPrefabReference":
            errors.append(f"{prefix} 番人の表示用 Prefab がありません。visualPrefab または visualPrefabReference を指定してください。")
            continue
        if not key:
            required = "phaseAddSpawners の prefabReference" if boss else "speciesPrefabs の prefab または prefabReference"
            errors.append(f"{path}:{line} {required} に本体 Prefab を指定してください。")
            continue
        if key not in prefabs:
            errors.append(f"{prefix}: .prefab と .meta の GUID を一意に解決できません。")
            continue
        prefab = prefabs[key]
        row["prefab"] = prefab.relative_to(root).as_posix()
        if role in ("prefabReference", "visualPrefabReference"):
            if key not in cached:
                cached[key] = list(actor_components(prefab, prefabs, scripts))
            owned = [(owner, active) for kind, _, owner, active in cached[key] if kind == "CharacterActor3D"]
            if role == "prefabReference":
                if len(owned) != 1 or not all(owned[0]):
                    errors.append(f"{prefix}: {row['prefab']} のルートに有効な CharacterActor3D を一つ配置してください。")
                elif not boss and not any(kind == "CharacterController" and owner == owned[0][0] and active
                                          for kind, _, owner, active in cached[key]):
                    errors.append(f"{prefix}: {row['prefab']} の召喚本体と同じルートに有効な CharacterController が必要です。")
            if role == "visualPrefabReference" and owned:
                errors.append(f"{prefix}: 表示専用 Prefab に CharacterActor3D があります。召喚本体との取り違えを確認してください。")
        if len(entries[key]) != 1:
            errors.append(f"{prefix}: AddressableAssetSettings に登録されたグループのエントリが {len(entries[key])} 件です。")
            continue
        group, address, assigned, schemas = entries[key][0]
        row.update(group=group, address=address, labels=sorted(assigned))
        sentinel = species == "cave-sentinel" or address == SENTINEL
        if role == "visualPrefabReference" and (key, sentinel) not in checked_visuals:
            checked_visuals.add((key, sentinel))
            errors.extend(f"{prefix}: {row['prefab']} {error}" for error in visual_errors(prefab, sentinel, assets))
        if len(schemas) != 1:
            errors.append(f"{prefix}: {group} の BundledAssetGroupSchema の紐付けを確認してください。")
            continue
        settings = ["m_IncludeInBuild", "m_IncludeAddressInCatalog", "m_IncludeGUIDInCatalog"]
        # Boss の追加兵は combat-presentation の先読みと別に GUID 指定で取得する。
        if not boss:
            settings.append("m_IncludeLabelsInCatalog")
            required = {LABEL, PROJECTILE} if role == "projectilePrefabReference" else {LABEL}
            for label in sorted(required):
                if label not in assigned or label not in registered:
                    errors.append(f"{prefix}: {group} のエントリと LabelTable に {label} を設定してください。")
        for setting in settings:
            if field(schemas[0], setting) != "1":
                errors.append(f"{prefix}: {group} の {setting} を有効にしてください。")
        if not address or addresses.get(address) != [key]:
            errors.append(f"{prefix}: {group} のアドレス {address!r} が未収録または重複しています。")
    return {"references": result, "errors": errors}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--json", action="store_true", help="参照欄、行番号、GUID、Prefab、グループとアドレスを表示")
    args = parser.parse_args()
    try:
        result = check()
    except (OSError, ValueError) as exc:
        print(json.dumps({"error": str(exc)}, ensure_ascii=False) if args.json else exc)
        return 2
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
    else:
        for error in result["errors"]:
            print(error)
        print(f"戦闘用の Addressables 参照 {len(result['references'])} 件、エラー {len(result['errors'])} 件")
    return int(bool(result["errors"]))


if __name__ == "__main__":
    raise SystemExit(main())
