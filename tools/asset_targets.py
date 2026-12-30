"""仮素材の代表欄を Unity Text の物体・型・プロパティ・参照先と照合する。"""

from collections import defaultdict
from functools import cache
from pathlib import Path
import re

from asset_impact import AUDIO
from check_authoring import OVERRIDE, records, ref, scalar
from check_combat_assets import actor_components, links_removed


ARRAY = re.compile(r"\.Array\.data\[\d+\]")
NATIVE_TYPES = {".mat": "Material", ".anim": "AnimationClip", ".controller": "AnimatorController"}
# CI では復元しない固定版 Dialogue Manager のルートと DialogueSystemController。
DIALOGUE = "58ac37417e60e534f91138088a3e6f70"


def references(text):
    """Unity の配列は親キーと同じ桁で始まり、先頭フィールドはハイフンと同じ行にある。"""
    parents = [(-1, "")]
    counters = defaultdict(int)
    for line in text.splitlines():
        value = line.lstrip(" ")
        depth = len(line) - len(value)
        if value.startswith("- "):
            while parents[-1][0] > depth:
                parents.pop()
            name = parents[-1][1]
            parents.append((depth + 1, f"{name}.Array.data[{counters[name]}]"))
            counters[name] += 1
            depth += 2
            value = value[2:]
        while parents[-1][0] >= depth:
            parents.pop()
        path = parents[-1][1]
        if not value.startswith("{"):
            field, colon, value = value.partition(":")
            if not colon:
                continue
            path = f"{path}.{field}" if path else field
            value = value.strip()
            if not value:
                parents.append((depth, path))
                continue
        if value.startswith("{fileID:"):
            pointer = ref(value.strip())
            if pointer != ("0", "") or value.strip() == "{fileID: 0}":
                yield path, pointer


def scene_objects(docs, overrides, removed):
    """Hierarchy と同じく、Transform の親をたどり同じ GameObject の部品に限定する。"""
    names, transforms, parts = {}, {}, defaultdict(list)
    nodes = {d.id: d for d in docs if not d.stripped and d.id not in removed}
    for obj in nodes.values():
        if obj.kind != "GameObject":
            continue
        names[obj.id] = overrides.get(obj.id, {}).get("m_Name", obj.fields.get("m_Name", ""))
        for key in re.findall(r"^  - component: \{fileID: (-?\d+)\}", obj.text, re.M):
            doc = nodes.get(key)
            if not doc or doc.owner != obj.id:
                continue
            parts[obj.id].append((doc.kind, doc.text, overrides.get(key, {})))
            if doc.kind in ("Transform", "RectTransform"):
                transforms[key] = doc
    for node in transforms.values():
        path, seen, current = [], set(), node
        while current and current.id not in seen:
            seen.add(current.id)
            path.append(names[current.owner])
            if current.fields.get("m_Father") == "{fileID: 0}":
                if all("/" not in part for part in path):
                    yield "/".join(reversed(path)), parts[node.owner]
                break
            parent, guid = ref(current.fields.get("m_Father", ""))
            current = transforms.get(parent) if not guid else None


def slots(groups, scene, component):
    if scene and len(groups) != 1:
        raise ValueError(f"対象の階層が {len(groups)} 件です。物体名と親を確認してください。")
    if not component:
        if not groups:
            raise ValueError("対象の物体がありません。")
        return []
    matches = [(body, changes) for group in groups for kind, body, changes in group if kind == component]
    if len(matches) != 1:
        raise ValueError(f"指定の名前と型の一致が {len(matches)} 件です。一つに特定してください。")
    body, changes = matches[0]
    if body is None:  # 非公開の Prefab では、シーンに保存された上書きだけを扱う。
        return [(key, value) for key, value in changes.items() if key == "initialDatabase"]
    return [(field, changes.get(field, value)) for field, value in references(body)]


def check(index, rows):
    errors = []
    scripts = {key: Path(path) for key, path in index.paths.items() if path.endswith(".cs")}
    prefabs = {key: index.root / path for key, path in index.paths.items() if path.endswith(".prefab")}

    @cache
    def documents(path):
        if path not in index.yaml:
            raise ValueError(f"Unity Text と .meta を確認してください。{path}")
        return list(records((index.root / path).read_text(encoding="utf-8-sig"), scripts))

    @cache
    def local_ids(path):
        if path in index.yaml:
            expected = NATIVE_TYPES.get(Path(path).suffix.lower())
            if expected:
                return {doc.id for doc in documents(path) if doc.kind == expected}
            ids = {doc.id for doc in documents(path) if doc.kind != "PrefabInstance"}
            if path.endswith(".prefab"):
                # 派生 Prefab の本体を指すシーンでは Actor の fileID が元の文書に直接現れない。
                ids.update(local for _, local, _, _ in actor_components(index.root / path, prefabs, scripts))
            return ids
        if Path(path).suffix.lower() in AUDIO:
            return {"8300000"}
        if path.endswith(".png"):
            meta = (index.root / (path + ".meta")).read_text(encoding="utf-8-sig")
            sprites = re.findall(r"^ +internalID: (-?\d+) *$", meta, re.M)
            if sprites and re.search(r"^  spriteMode: 2 *$", meta, re.M):
                return {"2800000", *sprites}
        return None  # それ以外のインポート形式は Unity でサブアセット ID を確認する。

    @cache
    def hierarchy(path, scene):
        docs = documents(path)
        result = defaultdict(list)
        if not scene:
            for doc in docs:
                result[doc.fields.get("m_Name", "")].append([(doc.kind, doc.text, {})])
            return result
        for name, parts in scene_objects(docs, {}, set()):
            result[name].append(parts)
        # 直属の派生 Prefab では、上書きを同じ元 GUID・対象 ID にだけ適用する。
        for doc in docs:
            if doc.kind != "PrefabInstance" or not re.search(r"^    m_TransformParent: \{fileID: 0\}", doc.text, re.M):
                continue
            guid = ref(doc.fields.get("m_SourcePrefab", ""))[1]
            changes = defaultdict(dict)
            for match in OVERRIDE.finditer(doc.text):
                if match[2] == guid:
                    prop = scalar(match[3])
                    changes[match[1]][prop] = scalar(match[4]) if prop == "m_Name" else ref(match[5])
            removed = set(links_removed(doc.text, guid))
            source = index.paths.get(guid)
            if source in index.yaml and source.endswith(".prefab"):
                for name, parts in scene_objects(documents(source), changes, removed):
                    result[name].append(parts)
            elif guid == DIALOGUE and "11426072" not in removed:
                name = changes["125852"].get("m_Name", "Dialogue Manager")
                result[name].append([("DialogueSystemController", None, changes["11426072"])])
        return result

    owners = {}
    for row in rows:
        target = row.get("target")
        if row.get("status") != "pending" or not target:
            continue
        file, name, kind, prop = (target.get(key, "") for key in ("file", "object", "component", "property"))
        path = row.get("placeholder")
        try:
            if not file or not name or ((path or prop or kind) and not (kind and prop)):
                raise ValueError("代表欄の file・object・component・property を確認してください。")
            scene = file.endswith((".unity", ".prefab"))
            if not scene and (not file.endswith((".asset", ".controller")) or not path):
                raise ValueError("空欄はシーンか Prefab の部品、他の代表欄は .asset か .controller を指定してください。")
            candidates = slots(hierarchy(file, scene).get(name, []), scene, kind)
            if kind == "AudioSource" and prop == "m_audioClip" and any(k == "m_Resource" for k, _ in candidates):
                raise ValueError("Unity 6 で編集できる m_Resource を指定してください。")
            if not prop:
                continue  # 物体だけの目印
            if path and (path not in index.guid or path == file):
                raise ValueError(f"仮素材と .meta を確認し、自身以外の参照先を指定してください。{path}")
            # PlaceholderBinding.FindReference と同じく、全添字を省略しても一つに特定できればよい。
            expected = index.guid.get(path, "")
            fields = [(field, local, key) for field, (local, key) in candidates if prop in (field, ARRAY.sub("", field))]
            matched = [(field, local) for field, local, key in fields if expected == key and bool(path) == (local != "0")]
            if not matched:
                actual = ", ".join(f"{field}={index.paths.get(key, key)} (fileID {local})"
                                   for field, local, key in fields[:3]) or "該当欄なし"
                raise ValueError(f"{path or '空欄'} を参照していません。現在 {actual}")
            if len(matched) != 1:
                raise ValueError(f"{len(matched)} 件一致しました。{matched[0][0]} など配列の添字を指定してください。")
            field, local = matched[0]
            slot = (file, name, kind, field)
            if slot in owners:
                raise ValueError(f"{owners[slot]} と代表欄 {field} が重複しています。")
            owners[slot] = row["id"]
            ids = local_ids(path) if path else None
            if ids is not None and local not in ids:
                expected = NATIVE_TYPES.get(Path(path).suffix.lower(), "参照先")
                raise ValueError(f"{field} の fileID {local} に一致する {expected} が {path} にありません。")
        except (OSError, ValueError) as exc:
            errors.append(f"{row['id']} {file} / {name} / {kind}.{prop} {exc}")
    return errors
