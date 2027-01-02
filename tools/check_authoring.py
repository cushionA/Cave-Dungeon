"""Unity を起動せず、3D シーンと Prefab に保存された配線と配置時の必須設定を検査する。"""

from __future__ import annotations

import argparse
from collections import defaultdict
from dataclasses import dataclass, replace
import json
import math
from pathlib import Path
import re
import sys

from check_build_placeholders import GUID
from check_expedition_scenes import rows

ROOT = Path(__file__).resolve().parents[1]
FOLDERS = ("Assets/Scenes", "Assets/MyAsset")
# PR CI では復元しない Pixel Crushers の Dialogue Manager。呼び元は検査し、内部は Editor に委ねる。
EXTERNAL_PREFABS = {"58ac37417e60e534f91138088a3e6f70"}
HEADER = re.compile(r"^--- !u!\d+ &(-?\d+)( stripped)?\n(\w+):\n", re.M)
FIELD = re.compile(r"^  (\w+): *(.*)$", re.M)
LOCAL = re.compile(r"^ *(?:- )?(?:(\w+): )?\{fileID: (-?\d+)\} *$", re.M)
REF = re.compile(r"\{fileID: (-?\d+)(?:, guid: ([a-fA-F0-9]{32}), type: \d+)?\}")
OVERRIDE = re.compile(r"^    - target: \{fileID: (-?\d+), guid: (\w+), type: \d+\}\n"
                      r"      propertyPath: (.+)\n      value: *(.*)\n      objectReference: (.*)$", re.M)

# 区画読込後に決まる BossEncounter3D.knight と C# 構築の UIDocument.sourceAsset などは任意。
# シーン内の参照はコンポーネント型、外部アセットは型または拡張子を照合する。
REQUIRED = {
    "AbilityGate3D": {"knight": "CharacterActor3D", "closedCollider": "BoxCollider"},
    "ExplosiveProp3D": {"hitCollider": "Collider"},
    "ExpeditionFastTravelPoint3D": {"arrivalAnchor": "Transform"},
    "ExpeditionSavePoint3D": {"knight": "CharacterActor3D", "respawnAnchor": "Transform"},
    "ExpeditionShop3D": {"catalog": "ExpeditionShopCatalog3D", "panel": "ExpeditionShopPanel3D"},
    "ExpeditionTutorialCourse3D": {"skip": "Lever3D", "finish": "Lever3D", "target": "ExplosiveProp3D"},
    "ExpeditionEventEntry3D": {"knight": "CharacterActor3D", "gameplayCamera": "Camera"},
    "ExpeditionEventPlayback3D": {"director": "PlayableDirector", "eventCamera": "Camera"},
    "PlayableDirector": {"m_PlayableAsset": ".playable"},
    "CharacterActor3D": {"characterInfo": "CharacterInfo"},
    "PlayerInput": {"m_Actions": ".inputactions"},
    "PlayerCharacterInput3D": {"attack3D": "AttackInfo"},
    "EncounterCombatant3D": {"attack": "AttackInfo"},
    "ProximityAttack3D": {"attack": "AttackInfo"},
    "ConsumablePickup3D": {"item": "ConsumableDefinition"},
    "BossEncounter3D": {"boss": "CharacterActor3D", "challenge": "ChallengeDefinition"},
    "EncounterGoal3D": {"goal": "BoxCollider", "challenge": "ChallengeDefinition"},
    "UIDocument": {"m_PanelSettings": "PanelSettings"},
    "CameraFollow3D": {"_target": "Transform"},
}
INTERACTION = {"Lever3D": ("5", "Switch"), "ExpeditionShop3D": ("1", "Shop"),
               "PermanentAbilityReward3D": ("7", "AbilityReward"),
               "ExpeditionSavePoint3D": ("0", "SavePoint"), "ExpeditionFastTravelPoint3D": ("0", "SavePoint")}
ARRAYS = {"linkedExplosives": "ExplosiveProp3D", "linkedProps": "ExplosiveProp3D",
          "toggledObjects": "GameObject", "activeWhenMet": "GameObject", "activeWhenUnmet": "GameObject"}
ON_INTERACTED = {"ExpeditionEventEntry3D": "Play", "ExpeditionSavePoint3D": "SaveCurrentSlot",
                 "ConsumablePickup3D": "Collect"}
RECEIVERS = {*ON_INTERACTED, "ExpeditionFlagState3D", "ExpeditionEventPlayback3D", "ExpeditionLoadoutPanel3D",
             "ExpeditionReinforcementDrill3D", "ExpeditionSummonDeployment3D", "CompanionAISettingsController"}


def scalar(raw):
    return raw.strip().strip("\"'").strip()


def ref(raw):
    m = REF.fullmatch(raw)
    return (m[1], (m[2] or "").lower()) if m else ("0", "")


def positive(raw):
    try:
        return math.isfinite(float(raw)) and float(raw) > 0
    except ValueError:
        return False


def array_size(raw, values):
    if raw.isdecimal() and len(raw) <= 8 and int(raw) <= len(values):
        return int(raw)
    return None


def barrier_error(values, objects):
    local, guid = ref(values.get("passageBarrier", ""))
    if local == "0":
        return None
    box = objects.get(local)
    if guid or not box or box.kind != "BoxCollider" or (not box.stripped and box.fields.get("m_IsTrigger") != "0"):
        return "passageBarrier には通行を止める非 Trigger の BoxCollider を指定してください。"
    return None


@dataclass
class Record:
    id: str
    kind: str
    line: int
    stripped: bool
    fields: dict[str, str]
    text: str

    @property
    def owner(self):
        return self.id if self.kind == "GameObject" else ref(self.fields.get("m_GameObject", ""))[0]


def records(text, assets=None):
    """Unity Text の文書境界を保つ。ID は JSON を通っても丸めない。"""
    headers = list(HEADER.finditer(text))
    if not text.startswith("%YAML") or not headers or len(headers) != text.count("\n--- !u!"):
        raise ValueError("Unity Text 形式で保存したシーンまたはアセットを指定してください。")
    line = text.count("\n", 0, headers[0].end()) + 1
    for i, m in enumerate(headers):
        body = text[m.end():headers[i+1].start() if i+1 < len(headers) else None]
        fields = {k: scalar(v) for k, v in FIELD.findall(body)}
        kind = m[3]
        if kind == "MonoBehaviour":
            kind = fields.get("m_EditorClassIdentifier", "").split(".")[-1] or kind
            if kind == "MonoBehaviour" and assets:
                script = assets.get(ref(fields.get("m_Script", ""))[1])
                if script and script.suffix == ".cs":
                    kind = script.stem
        yield Record(m[1], kind, line, bool(m[2]), fields, body)
        line += body.count("\n") + 2


class Catalog:
    def __init__(self, root):
        self.assets = {}
        self.prefabs = {}
        self.asset_types = {}
        self.requires = {}
        self.callbacks = {name: defaultdict(set) for name in RECEIVERS}
        self.callbacks.update(GameObject={"SetActive": {"bool"}}, TextMesh={"set_text": {"string"}})
        self.scenes = set()
        assets = root / "Assets"
        for folder in (*FOLDERS, "Assets/Integration", "Assets/Animations", "Assets"):
            base = root / folder
            for meta in base.glob("*.meta" if base == assets else "**/*.meta"):
                match = GUID.search(meta.read_bytes())
                path = meta.with_suffix("")
                if not match or not path.is_file():
                    continue
                guid = match[1].decode().lower()
                if guid in self.assets:
                    raise ValueError(f"GUID 重複 {guid} {path} / {self.assets[guid]}")
                self.assets[guid] = path
                if path.suffix == ".unity":
                    self.scenes.update([path.relative_to(root).as_posix(), path.stem])
        # ファイル名と同名のクラスを対象に、複数指定を含む RequireComponent 属性を拾う。
        for path in (assets / "MyAsset/Runtime").rglob("*.cs"):
            text = re.sub(r"//[^\n]*|/\*.*?\*/", "", path.read_text(encoding="utf-8-sig"), flags=re.S)
            types = re.findall(r"\bRequireComponent\s*\(([^\]]+)\)", text)
            if types:
                self.requires[path.stem] = set(re.findall(r"typeof\(\s*(\w+)\s*\)", " ".join(types)))
            # 同名の partial ファイルを含め、現在 Inspector で使う引数なし・単一引数の宣言を読む。
            receiver = path.stem.split(".")[0]
            if receiver in RECEIVERS:
                for name, arg in re.findall(r"\bpublic\s+void\s+(\w+)\s*\(\s*(?:(\w+)\s+\w+\s*)?\)", text):
                    self.callbacks[receiver][name].add(arg)

    def type_of(self, guid, local_id):
        path = self.assets.get(guid)
        if not path:
            return ""
        if path.suffix != ".asset":
            return path.suffix
        if guid not in self.asset_types:
            self.asset_types[guid] = {x.id: x.kind for x in records(path.read_text(encoding="utf-8-sig"), self.assets)}
        return self.asset_types[guid].get(local_id, "")

    def template(self, guid):
        if guid not in self.prefabs:
            path = self.assets.get(guid)
            self.prefabs[guid] = {}
            if path and path.suffix == ".prefab":
                self.prefabs[guid] = {x.id: x for x in records(path.read_text(encoding="utf-8-sig"), self.assets)}
        return self.prefabs[guid]


def flatten(doc):
    """配列と UnityEvent を Prefab の propertyPath にそろえ、上書きの対象を限定する。"""
    values = doc.fields.copy()
    for key in ARRAYS.keys() & values.keys():
        items = re.search(rf"^  {key}: *\n((?:  - .*\n)*)", doc.text, re.M)
        if items:
            rows = items[1].splitlines()
            values[key + ".Array.size"] = str(len(rows))
            for index, row in enumerate(rows):
                values[f"{key}.Array.data[{index}]"] = row[4:].strip()
    # SignalReceiver は m_Events の配列内に UnityEvent を保持する。
    events = re.finditer(r"^(?:  (\w+): *\n    |    - )m_PersistentCalls:\n( +)m_Calls: *(?:\[\])?\n"
                         r"((?:\2- .*\n|\2  .*\n)*)", doc.text, re.M)
    for number, event in enumerate(events):
        name = event[1] or f"m_Events.m_Events.Array.data[{number}]"
        prefix = name + ".m_PersistentCalls.m_Calls.Array"
        calls = re.split(r"^" + event[2] + "- ", event[3], flags=re.M)[1:]
        values[prefix + ".size"] = str(len(calls))
        for index, call in enumerate(calls):
            for name, value in re.findall(r"^ *(m_\w+): *(.*)$", call, re.M):
                if "Argument" in name and name != "m_Arguments":
                    name = "m_Arguments." + name
                values[f"{prefix}.data[{index}].{name}"] = scalar(value)
    return values


def check_callback(catalog, values, item, objects, error):
    method = values[item + ".m_MethodName"]
    local, guid = ref(values[item + ".m_Target"])
    target = objects(item + ".m_Target").get(local) if not guid else None
    declared = values.get(item + ".m_TargetAssemblyTypeName", "").split(",")[0].split(".")[-1]
    kind = target.kind if target else ""
    if ((declared in catalog.callbacks and declared != kind)
            or (method in ("MarkGlobalFlag", "MarkLocalFlag") and kind != "ExpeditionFlagState3D")):
        error("event", "m_Target", f"{method} の呼び先の型が一致しません。Inspector で相手を選び直してください。")
        return
    if kind not in catalog.callbacks:
        return
    signature = catalog.callbacks[kind].get(method)
    if not signature:
        error("event", "m_MethodName", f"{kind}.{method} を確認できません。呼び出す関数を選び直してください。")
        return
    # 動的な引数を渡すのは現行では onDeploymentResult の bool のみ。
    dynamic = "bool" if item.startswith("onDeploymentResult.") else ""
    mode = values.get(item + ".m_Mode")
    arg = {"0": dynamic, "1": "", "3": "int", "4": "float", "5": "string", "6": "bool"}.get(mode)
    if mode == "2":
        key = item + ".m_Arguments.m_ObjectArgument"
        arg = values.get(key + "AssemblyTypeName", "").split(",")[0].split(".")[-1]
        obj, guid = ref(values.get(key, ""))
        assigned = objects(key).get(obj) if not guid else None
        if not assigned or arg != assigned.kind:
            error("event", "m_ObjectArgument", f"{kind}.{method} に渡すオブジェクトと引数の型を確認してください。")
    if arg not in signature:
        error("event", "m_Mode", f"{kind}.{method} の引数が一致しません。関数と引数を選び直してください。")
    if method in ("MarkGlobalFlag", "MarkLocalFlag") and not values.get(item + ".m_Arguments.m_StringArgument"):
        error("event", "m_StringArgument", f"{kind}.{method} にフラグ ID を設定してください。")


def check_settings(catalog, doc, objects, overrides, scene, observed, error):
    values = flatten(doc) | overrides
    kind = doc.kind

    def reference(key, required_type):
        local, guid = ref(values.get(key, ""))
        target = objects(key).get(local) if not guid else None
        actual = catalog.type_of(guid, local) if guid else target.kind if target else ""
        if local != "0" and (actual == required_type or (required_type == "Collider" and actual.endswith("Collider"))):
            return target
        error("reference", key, f"{required_type} を割り当ててください。現在 {values.get(key) or '未設定'}")
        return None

    for key, expected in REQUIRED.get(kind, {}).items():
        if not scene and kind == "ExpeditionShop3D" and key == "catalog":
            continue
        if key == "m_PanelSettings" and ref(values.get("m_ParentUI", ""))[0] != "0":
            continue
        target = reference(key, expected)
        if kind == "ExpeditionEventEntry3D" and key == "knight" and target and not target.stripped:
            if not any(d.kind == "PlayerInput" and d.owner == target.owner and d.fields.get("m_Enabled") == "1"
                       for d in objects(key).values()):
                error("event", key, "イベントを起動する騎士に有効な PlayerInput が必要です。")
        if kind == "ExpeditionEventPlayback3D" and target and not target.stripped:
            owner = objects(key).get(target.owner)
            if ((owner and owner.fields.get("m_IsActive") == "0")
                    or (key == "director" and target.fields.get("m_Enabled") != "1")):
                error("event", key, f"再生開始時に {expected} の物体を有効にし、PlayableDirector をオンにしてください。")
        if target and not target.stripped and key in ("closedCollider", "hitCollider"):
            if target.fields.get("m_IsTrigger") != "0" or (key == "hitCollider" and (
                    doc.owner != target.owner or target.fields.get("m_Enabled") != "1")):
                error("collider", key, "非 Trigger の Collider を指定してください。爆発物は同じ物体の有効な Collider を使います。")

    if scene and (kind in ON_INTERACTED or kind == "ExpeditionEventPlayback3D") and values.get("m_Enabled") != "1":
        error("event", "m_Enabled", f"{kind} が無効なのでイベントを開始できません。")
    if kind == "AreaBoundaryTrigger3D":
        if message := barrier_error(values, objects("passageBarrier")):
            error("collider", "passageBarrier", message)
    if kind in ("AreaBoundaryTrigger3D", "ExpeditionEventEntry3D"):
        keys = ("sceneToLoad", "sceneToUnload") if kind == "AreaBoundaryTrigger3D" else ("eventScenePath",)
        if not any(values.get(key) for key in keys):
            error("scene", keys[0], "対象のシーンを設定してください。")
        for key in keys:
            if key == "eventScenePath" and values.get(key) and not values[key].endswith(".unity"):
                error("scene", key, "イベントシーンには Assets/ から .unity までの完全パスを指定してください。")
            elif values.get(key) and values[key] not in catalog.scenes:
                error("scene", key, f"{values[key]} に対応するシーンと .meta を確認してください。")
        if len(keys) == 2 and values.get(keys[0]) and values.get(keys[0]) == values.get(keys[1]):
            error("scene", keys[1], "同じシーンを同時にロード・アンロードできません。")
    if kind == "ExpeditionFlagState3D":
        flags = re.findall(r"^      flagId: *(.*)$", doc.text, re.M)
        if len(flags) != doc.text.count("    - scope:") or not all(map(scalar, flags)):
            error("flag", "flagId", "各条件にフラグ ID を入力してください。")
        if re.search(r"^    (?:- scope|mode): (?![01]$)", doc.text, re.M):
            error("flag", "conditions", "条件の結合方法とフラグの範囲を指定してください。")
    if kind == "CharacterMotor3D" and re.search(r"^  groundLayers:\n(?:    .*\n)*?    m_Bits: 0$", doc.text, re.M):
        error("ground", "groundLayers", "接地対象のレイヤーを選択してください。")
    if kind in ("AbilityGate3D", "PermanentAbilityReward3D"):
        key = "requiredAbility" if kind == "AbilityGate3D" else "ability"
        if values.get(key) not in {"4", "8", "16", "32"}:
            error("ability", key, "Enums.cs の有効な移動能力を一つ指定してください。")
    for key in {"ExplorationExperience3D": ["experience"], "NpcInteraction3D": ["interactionRadius"],
                "ExplosiveProp3D": ["blastRadius", "blastDamage"]}.get(kind, []):
        if not positive(values.get(key, "")):
            error("range", key, "正の有限値を指定してください。")
    for key in {"ExplorationExperience3D": ["rewardId"], "BossEncounter3D": ["bossId"],
                "ExpeditionSavePoint3D": ["savePointId"], "ExpeditionFastTravelPoint3D": ["pointId"]}.get(kind, []):
        if scene and not values.get(key):
            error("id", key, "配置先で ID を指定してください。")

    connected = observed
    for name, raw in values.items():
        if not name.endswith(".Array.size"):
            continue
        prefix = name[:-5]
        key = prefix.split(".")[0]
        event = ".m_PersistentCalls.m_Calls." in prefix
        if not event and key not in ARRAYS:
            continue
        count = array_size(raw, values)
        if count is None:
            error("array", name, "配列の要素数と保存内容を確認してください。")
            continue
        for index in range(count):
            item = f"{prefix}.data[{index}]"
            if not event:
                target = reference(item, ARRAYS[key])
                if target and key in ("linkedExplosives", "toggledObjects"):
                    connected = True
                if target and key in ("activeWhenMet", "activeWhenUnmet") and target.id == doc.owner:
                    error("flag", key, "ExpeditionFlagState3D 自身は切り替えられません。")
                continue
            if values.get(item + ".m_CallState") == "0":
                continue
            method = values.get(item + ".m_MethodName")
            target_id, _ = ref(values.get(item + ".m_Target", ""))
            if target_id == "0":
                error("event", "m_Target", f"{key}[{index}] の呼び先を指定してください。")
            elif not method:
                error("event", "m_MethodName", f"{key}[{index}] の関数を選択してください。")
            else:
                check_callback(catalog, values, item, objects, error)
            if key == "onPulled":
                connected = True

    if scene and kind == "Lever3D" and not connected:
        error("lever", "onPulled", "爆発物、切替対象、On Pulled のいずれかを指定するか、訓練場の出口につないでください。")


def ladder_endpoints(objects):
    # Ladder3D.Restore は同じ配置の上下端に操作先を登録する。片端だけでは登録されない。
    endpoints = set()
    for ladder in objects.values():
        if ladder.kind != "Ladder3D" or ladder.stripped or ladder.fields.get("m_Enabled") != "1":
            continue
        pair = {ref(ladder.fields.get(key, "")) for key in ("top", "bottom")}
        if len(pair) != 2 or any(guid or key not in objects or objects[key].kind != "NpcInteraction3D"
                                 or objects[key].fields.get("m_Enabled") != "1" for key, guid in pair):
            continue
        endpoints.update(key for key, _ in pair)
    return endpoints


def inspect(catalog, path, text):
    docs = {}
    issues = []
    scene = path.suffix == ".unity"
    display = path.relative_to(ROOT) if path.is_relative_to(ROOT) else path

    def report(doc, code, key, message, *, offset=None, instance=None):
        owner = docs.get(doc.owner)
        if instance:
            marker = re.search(r"propertyPath: m_Name\n      value: (.*)", instance.text)
            name = scalar(marker[1]) if marker else "Prefab"
        else:
            name = owner.fields.get("m_Name") if owner else None
        source = instance or doc
        if offset is None:
            token = re.search(rf"\b{re.escape(key)}(?:$|:)", source.text, re.M)
            offset = token.start() if token else 0
        issues.append(dict(path=display.as_posix(), line=source.line + source.text.count("\n", 0, offset),
                           object=name or doc.kind, fileID=source.id, component=doc.kind, code=code, field=key,
                           message=message))

    for doc in records(text, catalog.assets):
        if doc.id in docs:
            report(doc, "duplicate", "fileID", f"同一ファイルに ID {doc.id} が重複しています。")
        docs[doc.id] = doc

    observed = {ref(d.fields.get(key, ""))[0] for d in docs.values() if d.kind == "ExpeditionTutorialCourse3D"
                for key in ("skip", "finish")}
    observed_sources = {(ref(d.fields.get("m_PrefabInstance", ""))[0], ref(d.fields.get("m_CorrespondingSourceObject", ""))[0])
                        for d in docs.values() if d.stripped and d.id in observed and d.kind == "Lever3D"}
    components = {}
    for doc in docs.values():
        for ref_match in LOCAL.finditer(doc.text):
            if ref_match[2] != "0" and ref_match[2] not in docs:
                report(doc, "missing-local", ref_match[1] or "fileID",
                       f"このファイルに ID {ref_match[2]} がありません。参照を設定し直してください。", offset=ref_match.start())
        if doc.kind == "GameObject" and not doc.stripped:
            parts = {}
            for id_ in re.findall(r"^  - component: \{fileID: (-?\d+)\}", doc.text, re.M):
                if id_ not in docs or docs[id_].owner != doc.id or id_ in parts:
                    report(doc, "component", "m_Component", f"Component {id_} の欠落、所属または重複を修正してください。")
                else:
                    parts[id_] = docs[id_]
            if not any(d.kind in ("Transform", "RectTransform") for d in parts.values()):
                report(doc, "component", "m_Component", "Transform が見つかりません。")
            components[doc.id] = parts

    local_endpoints = ladder_endpoints(docs)

    def check_owner(doc, parts, endpoints, instance=None, overrides=None):
        by_kind = {d.kind: d for d in parts.values()}
        if "BossEncounter3D" in by_kind or "EncounterGoal3D" in by_kind:
            by_kind["EncounterSession3D"] = by_kind.get("BossEncounter3D") or by_kind["EncounterGoal3D"]
        for name in sorted(catalog.requires.get(doc.kind, set()) - by_kind.keys()):
            report(doc, "require", name, f"{doc.kind} と同じ物体に {name} を追加してください。", instance=instance)
        if scene and doc.kind == "NpcInteraction3D":
            config = flatten(doc) | (overrides or {}).get(doc.id, {})
            prefix = "onInteracted.m_PersistentCalls.m_Calls.Array"
            count = array_size(config.get(prefix + ".size", ""), config) or 0
            active = [f"{prefix}.data[{i}]" for i in range(count)
                      if config.get(f"{prefix}.data[{i}].m_CallState") in ("1", "2")]
            required = by_kind.keys() & ON_INTERACTED.keys()
            if required and config.get("m_Enabled") != "1":
                report(doc, "interaction", "m_Enabled", "操作を受け取る NpcInteraction3D を有効にしてください。", instance=instance)
            for receiver in sorted(required):
                target = by_kind[receiver]
                method = ON_INTERACTED[receiver]
                if not any(config.get(key + ".m_MethodName") == method and
                           ref(config.get(key + ".m_Target", "")) == (target.id, "") for key in active):
                    report(doc, "interaction", "onInteracted",
                           f"同じ物体の {receiver}.{method} を有効な On Interacted に登録してください。", instance=instance)
            if instance is None and "ExpeditionEventEntry3D" in required:
                # 同じシーンの入口はストリーミング先の自動検索に含まれない。
                entry = by_kind["ExpeditionEventEntry3D"]
                knight = docs.get(ref(entry.fields.get("knight", ""))[0])
                if knight and not knight.stripped:
                    inputs = [part for part in components.get(knight.owner, {}).values()
                              if part.kind == "PlayerCharacterInput3D" and part.fields.get("m_Enabled") == "1"]
                    if not any(ref(row.strip()) == (doc.id, "") for part in inputs
                               for row in rows(part.text, "interactionTargets")):
                        report(entry, "event", "interactionTargets",
                               f"騎士の PlayerCharacterInput3D を有効にし、操作対象に NpcInteraction3D ({doc.id}) を追加してください。")
            if (not required and not active and doc.id not in endpoints
                    and not (by_kind.keys() & (INTERACTION.keys() | {"WorldItemPickup3D"}))):
                report(doc, "interaction", "onInteracted", "操作を受け取るコンポーネントまたは有効な On Interacted を指定してください。", instance=instance)
        if doc.kind in INTERACTION and "NpcInteraction3D" in by_kind:
            npc = by_kind["NpcInteraction3D"]
            expected, label = INTERACTION[doc.kind]
            if npc.fields.get("interactionType") != expected:
                report(npc, "interaction", "interactionType", f"{doc.kind} 用に {label} を選んでください。", instance=instance)
        if doc.kind in ("AreaBoundaryTrigger3D", "ExplorationExperience3D"):
            boxes = [d for d in parts.values() if d.kind == "BoxCollider"]
            body = by_kind.get("Rigidbody")
            # 境界には通過を通知する Trigger と、隣の床を待つ非 Trigger の箱が共存できる。
            if boxes and not any(d.fields.get("m_IsTrigger") == d.fields.get("m_Enabled") == "1" for d in boxes):
                report(doc, "trigger", "BoxCollider", f"{doc.kind} の BoxCollider と Is Trigger をオンにしてください。", instance=instance)
            if body and (body.fields.get("m_IsKinematic") != "1" or body.fields.get("m_UseGravity") != "0"):
                report(doc, "trigger", "Rigidbody", f"{doc.kind} は Is Kinematic をオン、Use Gravity をオフにします。", instance=instance)

    def check_instance(instance):
        local_id, guid = ref(instance.fields.get("m_SourcePrefab", ""))
        if local_id == "0" or (guid not in catalog.assets and guid not in EXTERNAL_PREFABS):
            report(instance, "prefab", "m_SourcePrefab", "参照元の Prefab を復元してください。")
            return
        source = catalog.template(guid)
        relevant = [d for d in source.values() if not d.stripped and "m_Script" in d.fields]
        if not relevant:
            return
        removed = re.search(r"^    m_RemovedComponents:\n((?:    - .*\n)*)", instance.text, re.M)
        removed_ids = set(re.findall(r"fileID: (-?\d+)", removed[1])) if removed else set()
        overrides = defaultdict(dict)
        for match in OVERRIDE.finditer(instance.text):
            if match[2] == guid:
                key = scalar(match[3])
                overrides[match[1]][key] = scalar(match[4]) if match[5] == "{fileID: 0}" else match[5]
        # 元データを共有する別の配置には上書きを波及させない。参照先の Collider や Rigidbody にも適用する。
        effective = {key: replace(d, fields=d.fields | overrides[key]) if key in overrides else d
                     for key, d in source.items() if key not in removed_ids}
        by_owner = defaultdict(dict)
        for item in effective.values():
            if item.kind != "GameObject":
                by_owner[item.owner][item.id] = item
        endpoints = ladder_endpoints(effective)
        for part in relevant:
            if part.id in removed_ids or part.owner not in effective or effective[part.owner].stripped:
                continue
            check_owner(part, by_owner[part.owner], endpoints, instance, overrides)
            changes = overrides[part.id]
            check_settings(catalog, part, lambda key: docs if key in changes else effective, changes, scene,
                           (instance.id, part.id) in observed_sources,
                           lambda *args: report(part, *args, instance=instance))

    for doc in docs.values():
        if doc.stripped:
            continue
        if doc.kind == "PrefabInstance":
            check_instance(doc)
            continue
        if "m_EditorClassIdentifier" in doc.fields or "m_Script" in doc.fields or doc.kind == "MonoBehaviour":
            script_id, guid = ref(doc.fields.get("m_Script", ""))
            script = catalog.assets.get(guid)
            project = "::Game.Runtime." in doc.fields.get("m_EditorClassIdentifier", "") or doc.kind == "MonoBehaviour"
            if not guid or script_id == "0" or (project and (not script or script.suffix != ".cs" or
                    script.stem != doc.kind or script_id != "11500000")):
                report(doc, "script", "m_Script", f"{doc.kind} のスクリプトと .cs.meta を復元してください。")
        if "m_GameObject" not in doc.fields and "m_Script" not in doc.fields:
            continue
        owner = docs.get(doc.owner)
        if not owner or owner.kind != "GameObject":
            report(doc, "component", "m_GameObject", "所属する GameObject がありません。")
        elif not owner.stripped:
            parts = components[doc.owner]
            if doc.id not in parts:
                report(doc, "component", "m_Component", f"GameObject に {doc.kind} を登録し直してください。")
            check_owner(doc, parts, local_endpoints)
        if "m_Script" in doc.fields or doc.kind in REQUIRED:
            check_settings(catalog, doc, lambda key: docs, {}, scene, doc.id in observed, lambda *args: report(doc, *args))
    return issues


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", type=Path, nargs="*", help="検査する .unity または .prefab（既定は Scenes と MyAsset 配下）")
    parser.add_argument("--json", action="store_true", help="JSON で出力")
    args = parser.parse_args()
    paths = args.paths or sorted(p for folder in FOLDERS for p in (ROOT / folder).rglob("*")
                                 if p.suffix in (".unity", ".prefab"))
    issues = []
    try:
        if not paths:
            raise ValueError("シーン・Prefab がありません。")
        catalog = Catalog(ROOT)
        for path in paths:
            try:
                if path.suffix not in (".unity", ".prefab"):
                    raise ValueError(".unity または .prefab を指定してください。")
                issues.extend(inspect(catalog, path, path.read_text(encoding="utf-8-sig")))
            except (OSError, ValueError) as error:
                raise ValueError(f"{path} {error}") from error
    except (OSError, ValueError) as error:
        if args.json:
            print(json.dumps({"error": str(error)}, ensure_ascii=False))
        else:
            print(error, file=sys.stderr)
        return 2
    if args.json:
        print(json.dumps({"files": len(paths), "issues": issues}, ensure_ascii=False))
    else:
        for i in issues:
            print(f"{i['path']}:{i['line']} [{i['code']}] {i['object']} ({i['fileID']}) "
                  f"{i['component']}.{i['field']} {i['message']}")
        print(f"シーン・Prefab {len(paths)} 件を検査、設定エラー {len(issues)} 件")
    return int(bool(issues))


if __name__ == "__main__":
    sys.exit(main())
