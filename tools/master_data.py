"""Unity のマスタと AI の直接参照を、Editor を起動せずに照合する。"""

import argparse
from collections import Counter
import csv
from dataclasses import dataclass
from functools import partial
from hashlib import sha256
import json
from pathlib import Path
import re
import sys

from check_authoring import OVERRIDE, REF, records, ref
from check_build_placeholders import GUID
from master_patch import EDITABLE, check_number, csv_row, patch_csv


ROOTS = (Path("Assets/MyAsset"), Path("Assets/Animations"))
SCENES = Path("Assets/Scenes")
AI_FIELDS = {
    "EncounterCombatant3D": ("attackRange", "assignmentPriority", "searchSeconds", "flankSeconds",
                            "projectileGuardDuration", "prefersFrontStation", "avoidOverlappingShots"),
    "ProximityAttack3D": ("activationDistance", "cooldown"),
    "CompanionController3D": ("persistentAiId", "sightRange", "followDistance", "cooperationRange",
                              "cooperationMpCost", "cooperationCooldown", "useDecisionTable"),
    "EncounterCombat3D": ("sightRange", "useDecisionTable", "enemyRallyOnStart", "minimumRallyMembers"),
}
DOCUMENT = re.compile(r"(?m)^--- !u!(\d+) &(-?\d+)( stripped)?\r?$")
CLASS = re.compile(r"(?m)^  m_EditorClassIdentifier: (?:Game\.Core::Game\.Core|GameCode::Game\.Runtime)\.(\w+)\s*$")
FIELD = re.compile(r"^( +)(\w+): *(.*)$")


def label(value):
    if value.startswith('"') and value.endswith('"'):
        return json.loads(value)
    if value.startswith("'") and value.endswith("'"):
        return value[1:-1].replace("''", "'")
    return value


def guid(path):
    meta = Path(str(path) + ".meta")
    found = GUID.search(meta.read_bytes())
    if not found:
        raise ValueError(f"{meta} に GUID がありません。")
    return found[1].decode().lower()


def key(pointer, owner=None):
    local_id, external = ref(pointer)
    return external or owner, local_id


def fields(body, path):
    """序数のないマッピングのみ。配列中の同名の値は独立した欄として扱わない。"""
    result = {}
    stack = []
    skip = None
    for i, line in enumerate(body.splitlines()):
        depth = len(line) - len(line.lstrip(" "))
        if skip is not None and depth > skip:
            continue
        skip = None
        if line.lstrip(" ").startswith("- "):
            skip = depth
            continue
        found = FIELD.fullmatch(line)
        if not found:
            continue
        while stack and stack[-1][0] >= depth:
            stack.pop()
        if not found[3]:
            stack.append((depth, found[2]))
            continue
        field = ".".join([name for _, name in stack] + [found[2]])
        if field in result:
            raise ValueError(f"{path} の {field} が重複しています。")
        result[field] = (i, found[3].rstrip())
    return result


@dataclass
class Asset:
    path: Path
    guid: str
    file_id: str
    kind: str
    data: bytes
    body: str
    values: dict
    lines: dict

    @property
    def name(self):
        return label(self.values.get("attackName") or self.values.get("m_Name", ""))

    def row(self):
        row = {"type": self.kind, "name": self.name, "path": self.path.as_posix(),
               "guid": self.guid, "fileID": self.file_id, "sha256": sha256(self.data).hexdigest()}
        columns = EDITABLE.get(self.kind, ()) + ("category", "attack3D.shape", "motion", "persistentId")
        row.update((field, self.values[field]) for field in columns if field in self.values)
        return row


def script_kind(doc, path, scripts, expected):
    local_id, script_guid = ref(doc.fields.get("m_Script", ""))
    script = scripts.get(script_guid)
    kind = script.stem if script else None
    if (expected and kind != expected) or (kind and local_id != "11500000"):
        raise ValueError(f"{path}:{doc.line} の m_Script が {expected or kind}.cs を参照していません。"
                         "GUID と fileID 11500000 を確認してください。")
    return kind


def catalog(scripts):
    assets = {}
    paths = {}
    actions = set()
    for root in ROOTS:
        for path in sorted(root.rglob("*.asset")):
            raw = path.read_bytes()
            if not raw.startswith((b"%YAML", b"\xef\xbb\xbf%YAML")):
                raise ValueError(f"{path} は Unity テキスト形式ではありません。")
            data = raw.decode("utf-8-sig").replace("\r\n", "\n")
            for doc in records(data):
                body = doc.text
                identifier = CLASS.search(body)
                kind = script_kind(doc, path, scripts, identifier[1] if identifier else None)
                if not kind:
                    continue
                asset_id = guid(path)
                if paths.setdefault(asset_id, path) != path or (asset_id, doc.id) in assets:
                    raise ValueError(f"GUID または fileID が重複しています。{asset_id} {paths[asset_id]} {path}")
                if kind in ("AttackInfo", "ActionDefinition"):
                    if asset_id in actions:
                        raise ValueError(f"{path} 内の複数の行動が同じ GUID {asset_id} を共有しています。")
                    actions.add(asset_id)
                mapping = fields(body, path)
                assets[asset_id, doc.id] = Asset(
                    path, asset_id, doc.id, kind, raw, body,
                    {k: v for k, (_, v) in mapping.items()},
                    {k: doc.line - 1 + i for k, (i, _) in mapping.items()})
    if not any(asset.kind == "AttackInfo" for asset in assets.values()):
        raise ValueError(f"{ROOTS[0]} に AttackInfo が見つかりません。プロジェクト直下で実行してください。")
    return assets


def require_reference(assets, value, kind, location, owner=None):
    linked = assets.get(key(value, owner))
    if not linked or linked.kind != kind:
        raise ValueError(f"{location} から {kind} を参照できません。{value}")
    return linked


def array_entries(body, name):
    """Unity Text の直下の配列のみ。要素内の子フィールドも保持する。"""
    block = re.search(rf"(?m)^  {name}: *\n((?:(?:  -|    ).*\n?)*)", body)
    return [s.strip() for s in re.split(r"(?m)^  -", block[1])[1:]] if block else []


def body_layers():
    path = Path("ProjectSettings/TagManager.asset")
    layers = array_entries(path.read_text(encoding="utf-8-sig"), "layers")
    expected = {"Player", "Enemy", "Companion"}
    names = [label(value) for value in layers]
    if not expected.issubset(names):
        raise ValueError(f"{path} の layers に Player・Enemy・Companion が必要です。")
    return sum(1 << i for i, name in enumerate(names) if name in expected)


def validate_asset(asset, assets, *, target_mask):
    values = asset.values
    for field in EDITABLE.get(asset.kind, ()):
        if field in values:
            check_number(field, values[field], values)
    if asset.kind in ("ActionDefinition", "AttackInfo"):
        if label(values.get("persistentId", "")) != asset.guid:
            raise ValueError(f"persistentId と .meta の GUID が一致しません。期待値 {asset.guid}")
        require_reference(assets, values.get("motion", ""), "MotionDefinition", "motion", asset.guid)
        for index, item in enumerate(array_entries(asset.body, "transitions")):
            target = re.search(r"(?m)^ *next: (.*)$", item)
            dest = assets.get(key(target[1], asset.guid)) if target else None
            if not dest or dest.kind not in ("ActionDefinition", "AttackInfo"):
                raise ValueError(f"transitions[{index}].next に遷移先の行動か技を指定してください。")
    if asset.kind == "CharacterInfo" and "maxHp" not in values:
        raise ValueError("maxHp が未設定です。")
    if asset.kind == "EquipmentDefinition":
        # 単発技の null は既存技の継承。配列内の null は実際のコンボの欠番になる。
        for block in re.finditer(r"(?m)^ +lightCombo: *\n((?: +- .*\n)*)", asset.body):
            for item in block[1].splitlines():
                require_reference(assets, item.strip()[2:], "AttackInfo", "lightCombo", asset.guid)
        for field, value in re.findall(
                r"(?m)^ +(heavy|heavyFollowUp|stanceLight|stanceHeavy|technique|guardAttack): (.+)$", asset.body):
            if value != "{fileID: 0}":
                require_reference(assets, value, "AttackInfo", field, asset.guid)
        cores = set()
        for value in re.findall(r"(?m)^  - core: (.+)$", asset.body):
            core = require_reference(assets, value, "EquipmentDefinition", "core", asset.guid)
            if core.values.get("_slot") != "2" or core.guid in cores:
                raise ValueError(f"コア以外または重複した技の上書きです。{core.path}")
            cores.add(core.guid)
    if asset.kind != "AttackInfo":
        return
    if not label(values.get("attackName", "")).strip():
        raise ValueError("attackName が未設定です。")
    shape = values.get("attack3D.shape")
    if shape not in ("1", "2", "3"):
        raise ValueError("attack3D.shape は近接 1、床 2、飛翔体 3 から選びます。")
    mask = int(values.get("attack3D.targetLayers.m_Bits", "0"))
    if not 0 < mask <= 0xffffffff:
        raise ValueError("attack3D.targetLayers が空です。")
    if not mask & target_mask:
        raise ValueError(f"attack3D.targetLayers ({mask}) に Player・Enemy・Companion のいずれかが必要です。")
    if values.get("projectileInfo.hasProjectile", "0") != ("1" if shape == "3" else "0"):
        raise ValueError("attack3D.shape と projectileInfo.hasProjectile が一致しません。")
    if shape == "1":
        extents = re.fullmatch(r"\{x: ([^,]+), y: ([^,]+), z: ([^}]+)\}", values.get("attack3D.halfExtents", ""))
        if not extents:
            raise ValueError("attack3D.halfExtents が未設定です。")
        for extent in extents.groups():
            check_number("attack3D.halfExtents", extent, values)
    required = {"1": (), "2": ("attack3D.radius",),
                "3": ("attack3D.projectileRadius", "projectileInfo.speed", "projectileInfo.lifetime")}
    for field in ("damageMultiplier", *required[shape]):
        if field not in values:
            raise ValueError(f"{field} が未設定です。")
    companion = values.get("companionProjectile", "{fileID: 0}")
    if companion != "{fileID: 0}":
        projectile = require_reference(assets, companion, "AttackInfo", "companionProjectile", asset.guid)
        if projectile.values.get("attack3D.shape") != "3":
            raise ValueError("companionProjectile の参照先が飛翔体ではありません。")


def prefabs_and_scenes():
    yield from sorted(ROOTS[0].rglob("*.prefab"))
    yield from sorted(SCENES.rglob("*.unity"))


def references(assets, query):
    targets = [asset for asset in assets.values() if query in
               (asset.path.as_posix(), asset.path.stem, asset.name, asset.guid,
                f"{asset.guid}:{asset.file_id}")]
    if len(targets) != 1:
        raise ValueError(f"一致が {len(targets)} 件です。list で guid:fileID を確認してください。")
    target = targets[0]
    outgoing = []
    incoming = []
    for path in [*dict.fromkeys(a.path for a in assets.values()), *prefabs_and_scenes()]:
        data = path.read_text(encoding="utf-8-sig")
        if path != target.path and target.guid not in data.lower():
            continue
        current = None
        for i, line in enumerate(data.splitlines(), 1):
            if line.startswith("--- "):
                header = DOCUMENT.fullmatch(line)
                current = header[2] if header else None
            for pointer in REF.finditer(line):
                to = key(pointer[0], target.guid if path == target.path else None)
                if to == (target.guid, target.file_id):
                    incoming.append({"path": path.as_posix(), "line": i, "field": line.strip()})
                if path == target.path and current == target.file_id and to in assets:
                    outgoing.append({"path": assets[to].path.as_posix(), "name": assets[to].name,
                                     "line": i, "field": line.strip()})
            if line.strip().startswith("actionDefinitionId:") and target.guid in line:
                incoming.append({"path": path.as_posix(), "line": i, "field": line.strip()})
    return {"target": target.row(), "incoming": incoming, "outgoing": outgoing}


def companion_slots(body, attacks, location):
    # ActionDefinitionReference.Resolve は ID が空のときだけ旧配列番号を参照する。
    result = []
    for slot in re.finditer(r"(?m)^      - execType: ([01]) *\n((?:        .*\n)*)", body):
        values = {k: v for k, (_, v) in fields(slot[2], location).items()}
        identifier = label(values.get("actionDefinitionId", ""))
        if identifier:
            matches = [a for a in attacks if label(a.values.get("persistentId", "")) == identifier]
        else:
            index = int(values.get("paramId", "0"))
            matches = [attacks[index]] if 0 <= index < len(attacks) else []
        if len(matches) != 1:
            raise ValueError(f"{location} の技が一意に決まりません。{values}")
        result.append(matches[0].name)
    return result


def ai_components(path, prefabs, templates, scripts, stack=()):
    """未展開の Prefab は利用側の上書きだけを重ねる。stripped の設定は二重に数えない。"""
    if path in stack:
        raise ValueError(f"Prefab の循環参照があります。{path}")
    data = path.read_text(encoding="utf-8-sig")
    docs = list(records(data, scripts))
    names = {doc.id: label(name[1]) for doc in docs if doc.kind == "GameObject"
             and (name := re.search(r"(?m)^  m_Name: *(.*)$", doc.text))}
    for doc in docs:
        if doc.stripped:
            continue
        if doc.kind in AI_FIELDS or doc.kind == "CharacterActor3D":
            script_kind(doc, path, scripts, doc.kind)
            values = doc.fields.copy()
            values["_owner"] = doc.owner
            yield doc.id, doc.kind, values, doc.text, names.get(doc.owner, path.stem), {"line": doc.line}
            continue
        if doc.kind != "PrefabInstance":
            continue
        source, _ = key(doc.fields.get("m_SourcePrefab", ""))
        if source not in prefabs:
            continue
        prefab = prefabs[source]
        if prefab not in templates:
            templates[prefab] = list(ai_components(prefab, prefabs, templates, scripts, stack + (path,)))
        for component, kind, original, raw, name, _ in templates[prefab]:
            removed = re.search(r"(?m)^    m_RemovedComponents: *\n((?:    - .*\n)*)", doc.text)
            if removed and (source, component) in [key(p[0]) for p in REF.finditer(removed[1])]:
                continue
            values = original.copy()
            for target, asset_id, prop, value, pointer in OVERRIDE.findall(doc.text):
                if asset_id.lower() != source:
                    continue
                prop = label(prop)
                if prop == "m_Name" and target == values["_owner"]:
                    name = label(value)
                if target == component:
                    is_ref = prop == "attack" or prop.startswith(("attacks.Array.data[", "attackMotions.Array.data["))
                    values[prop] = pointer if is_ref else value
            # 6.7 の派生 Prefab で上書き先に使われる local ID。シーンでは配置元と Instance を記録する。
            local = str((int(doc.id) ^ int(component)) & ((1 << 63) - 1))
            values["_owner"] = str((int(doc.id) ^ int(values["_owner"])) & ((1 << 63) - 1))
            yield local, kind, values, raw, name, {"prefab": prefab.as_posix(), "line": doc.line,
                                                  "instance": doc.id, "component": component}


def reference_array(assets, body, values, name, types):
    """技配列と身体固有の技・モーション対に配置先の上書きを重ねる。"""
    entries = array_entries(body, name)
    size = int(values.get(f"{name}.Array.size", len(entries)))
    if size < 0:
        raise ValueError(f"{name}.Array.size が不正です。{size}")
    result = []
    for i in range(size):
        entry = entries[i] if i < len(entries) else ""
        for field, kind in types.items():
            value = entry
            if field:
                raw = re.search(rf"(?m)^ *{field}: (.*)$", entry)
                value = raw[1] if raw else ""
            suffix = f".{field}" if field else ""
            pointer = values.get(f"{name}.Array.data[{i}]{suffix}", value)
            result.append(require_reference(assets, pointer, kind, f"{name}[{i}]{suffix}"))
    return result


def ai_records(assets, errors, scripts):
    prefabs = {}
    for path in sorted(ROOTS[0].rglob("*.prefab")):
        asset_id = guid(path)
        if asset_id in prefabs:
            raise ValueError(f"Prefab の GUID {asset_id} が重複しています。{path} {prefabs[asset_id]}")
        prefabs[asset_id] = path
    templates = {}
    for path in prefabs_and_scenes():
        if path not in templates:
            templates[path] = list(ai_components(path, prefabs, templates, scripts))
        for component in templates[path]:
            _, kind, values, body, _, details = component
            if kind == "CharacterActor3D":
                # 身体固有のモーションは任意。登録した行は攻撃とモーションの対で必要。
                try:
                    reference_array(assets, body, values, "attackMotions",
                                    {"attack": "AttackInfo", "motion": "MotionDefinition"})
                except ValueError as exc:
                    errors.append(f"{path}:{details['line']} {kind} {exc}")
                continue
            yield ai_row(assets, path, *component, errors)


def ai_row(assets, path, file_id, kind, values, body, name, details, errors):
    location = f"{path}:{details['line']} {kind}"
    row = {"path": path.as_posix(), "type": kind, "name": name, **details}
    if "instance" not in row:
        row["fileID"] = file_id
    row.update((field, values[field]) for field in AI_FIELDS[kind] if field in values)
    try:
        if kind in ("EncounterCombatant3D", "ProximityAttack3D"):
            attack = require_reference(assets, values.get("attack", ""), "AttackInfo", "attack")
            row.update(attack=attack.name, attackGuid=attack.guid)
        for field in ("attackRange", "cooldown", "activationDistance", "sightRange", "projectileGuardDuration"):
            if field in values:
                check_number(field, values[field], values)
        if kind == "CompanionController3D":
            attacks = reference_array(assets, body, values, "attacks", {"": "AttackInfo"})
            row["attacks"] = [a.name for a in attacks]
            row["modes"] = [label(v) for v in re.findall(r"(?m)^    - modeName: *(.*)$", body)]
            row["slots"] = companion_slots(body, attacks, location)
    except ValueError as exc:
        errors.append(f"{location} {exc}")
    return row


def emit(rows, args):
    rows = [row for row in rows if (not args.type or args.type == row["type"])
            and any(args.query.casefold() in str(v).casefold() for v in row.values())]
    if args.format == "csv":
        writer = csv.DictWriter(sys.stdout, fieldnames=list(dict.fromkeys(k for row in rows for k in row)),
                                lineterminator="\n")
        writer.writeheader()
        writer.writerows(csv_row(row) for row in rows)
    else:
        print(json.dumps(rows, ensure_ascii=False, indent=2))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest="action", required=True)
    for name, help_text in (("list", "マスタ一覧。CSV で数値調整が可能"), ("ai", "AI と技の割り当て")):
        action = actions.add_parser(name, help=help_text)
        action.add_argument("--type", help="AttackInfo、CharacterInfo、EncounterCombatant3D など")
        action.add_argument("--query", default="", help="名前やファイル、ID の部分一致")
        action.add_argument("--format", choices=["json", "csv"], default="json")
    actions.add_parser("check", help="マスタ・3D 技・AI の検査")
    actions.add_parser("refs", help="参照元と参照先").add_argument("target", help="名前、GUID または GUID:fileID")
    patch = actions.add_parser("patch", allow_abbrev=False, help="list --format csv の変更予定を表示")
    patch.add_argument("csv", type=Path)
    patch.add_argument("--apply", action="store_true", help="検査後に数値だけを反映")
    args = parser.parse_args(argv)
    try:
        scripts = {guid(path): path for path in ROOTS[0].rglob("*.cs")}
        assets = catalog(scripts)
        if args.action == "list":
            emit([a.row() for a in assets.values()], args)
            return 0
        if args.action == "refs":
            print(json.dumps(references(assets, args.target), ensure_ascii=False, indent=2))
            return 0
        if args.action in ("patch", "check"):
            validate = partial(validate_asset, target_mask=body_layers())
        if args.action == "patch":
            result = patch_csv(assets, args.csv, args.apply, validate)
            print(json.dumps(result, ensure_ascii=False, indent=2))
            return 0
        errors = []
        ai = list(ai_records(assets, errors, scripts))
        if args.action == "ai":
            emit(ai, args)
            for error in errors:
                print(error, file=sys.stderr)
        else:
            for asset in assets.values():
                try:
                    validate(asset, assets)
                except ValueError as exc:
                    errors.append(f"{asset.path}#{asset.file_id} {exc}")
            print(json.dumps({"assets": Counter(a.kind for a in assets.values()),
                              "ai": Counter(row["type"] for row in ai), "errors": errors}, ensure_ascii=False))
        return int(bool(errors))
    except (OSError, ValueError, csv.Error) as exc:
        print(exc, file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
