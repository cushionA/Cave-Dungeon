"""戦闘で先読みする Prefab の AssetReference とビルド対象の Addressables を照合する。"""

import argparse
from collections import defaultdict
import json
from pathlib import Path
import re

from check_authoring import FOLDERS, OVERRIDE, records, ref, scalar
from check_expedition_scenes import field, rows
from check_ui import LINK, guid, included_addresses, read

ROOT = Path(__file__).resolve().parents[1]
FIELDS = ("prefabReference", "visualPrefabReference", "projectilePrefabReference",
          "hitEffectReference", "effectPrefabReference")
DIRECT = re.compile(r"^ +(?:- )?(\w+): *\n +m_AssetGUID: *(.*)$", re.M)
LABEL = "combat-presentation"
PROJECTILE = "projectile-visual"


def missing_actor_rows(doc):
    # 召喚は SpeciesPrefab.prefab に直接割り当てられる。ボスの _directPrefab は NonSerialized。
    boss = doc.kind == "BossEncounter3D"
    name = "phaseAddSpawners" if boss else "speciesPrefabs"
    offset = 0
    for row in rows(doc.text, name):
        start = doc.text.index(row, offset)
        offset = start + len(row)
        if not boss and ref(field(row, "prefab"))[0] != "0":
            continue
        if not any(m[1] == "prefabReference" and scalar(m[2]) for m in DIRECT.finditer("    " + row)):
            yield doc.line + doc.text.count("\n", 0, start), boss


def uses(path, text):
    if not text.startswith("%YAML") or not any(k in text for k in ("m_AssetGUID", "speciesPrefabs:", "phaseAddSpawners:")):
        return
    for doc in records(text):
        if doc.stripped:
            continue
        if doc.kind in ("ExpeditionSummonDeployment3D", "BossEncounter3D"):
            for line, boss in missing_actor_rows(doc):
                yield path, line, "prefabReference", "", boss
        for match in DIRECT.finditer(doc.text):
            role, value = match[1], scalar(match[2])
            if not value or role not in FIELDS:
                continue
            if role == "projectilePrefabReference" and re.search(r"^    hasProjectile: 0 *$", doc.text, re.M):
                continue
            yield path, doc.line + doc.text.count("\n", 0, match.start(2)), role, value, doc.kind == "BossEncounter3D"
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
                    yield path, doc.line + doc.text.count("\n", 0, match.start(4)), parts[-2], value, boss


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


def check(root=ROOT):
    errors = []
    result = []
    entries, addresses, registered = catalog(root, errors)
    prefabs = {}
    duplicates = set()
    for path in (root / "Assets").rglob("*.prefab"):
        if key := guid(path):
            if key in prefabs:
                duplicates.add(key)
            prefabs[key] = path
    script = root / "Assets/MyAsset/Runtime/Character/CharacterActor3D.cs"
    scripts = {guid(script): script} if script.is_file() else {}
    cached = {}
    references = (use for folder in FOLDERS for file in sorted((root / folder).rglob("*"))
                  if file.suffix in (".asset", ".unity", ".prefab") and file.is_file()
                  for use in uses(file.relative_to(root).as_posix(), read(file)))
    for path, line, role, key, boss in references:
        prefix = f"{path}:{line} {role} {key}"
        row = dict(path=path, line=line, field=role, guid=key)
        result.append(row)
        if not key:
            required = "phaseAddSpawners の prefabReference" if boss else "speciesPrefabs の prefab または prefabReference"
            errors.append(f"{path}:{line} {required} に本体 Prefab を指定してください。")
            continue
        if key not in prefabs or key in duplicates:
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
