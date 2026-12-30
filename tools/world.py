"""遠征の地図、境界、フラグの読み書き、UnityEvent とイベントの行き先を検索・照合する。"""

import argparse
from bisect import bisect_right
from collections import Counter, defaultdict
import json
from pathlib import Path
import re
import sys

import check_flags
from check_authoring import barrier_error, records, ref, positive
from check_expedition_scenes import HUB, REACHES, field, rows

ROOT = Path(__file__).resolve().parents[1]


def decode(text):
    # Unity は日本語を \\uXXXX で保存することがある。
    if "\\u" in text:
        try:
            return json.loads('"' + text + '"')
        except ValueError:
            pass
    return text


def route(doc):
    direction = re.search(r"y: ([-.\d]+)", doc.fields.get("expectedEntryDirection", ""))
    return dict(line=doc.line, load=doc.fields.get("sceneToLoad", ""), unload=doc.fields.get("sceneToUnload", ""),
                direction=float(direction[1]) if direction else 0, barrier=ref(doc.fields.get("passageBarrier", ""))[0])


def boundary_errors(scenes):
    """LongExpeditionBuilder.Routes の前進・引き返し・退出を全区画で照合する。"""
    hub = HUB.as_posix()
    # 2 桁以上の連番。100 番以降も 10 番と 11 番の間に挟まない。
    paths = sorted((p for p in scenes if Path(p).parent == REACHES and Path(p).stem.startswith("Reach")),
                   key=lambda p: (len(p), p))
    if not paths or hub not in scenes:
        yield f"{hub} または {REACHES} のシーンがありません。"
        return
    ordered = [hub, *paths]
    for i, path in enumerate(ordered):
        expected = []
        for step in (-1, 1):
            if not 0 <= i + step < len(ordered):
                continue
            neighbour = ordered[i + step]
            # 第一区画から常駐の野営地へ戻るときは待機用の箱も野営地の解放も不要。
            expected.append((neighbour, "", step, neighbour != hub))
            if neighbour != hub:
                expected.append((path, neighbour, -step, False))
        actual = [(r["load"], r["unload"], r["direction"], r["barrier"] != "0") for r in scenes[path]["routes"]]
        if Counter(expected) != Counter(actual):
            yield (f"{path} 境界の指定 (load, unload, 方向, 待機用の箱) "
                   f"不足 {list((Counter(expected)-Counter(actual)).elements())} "
                   f"余分 {list((Counter(actual)-Counter(expected)).elements())}")


def event_errors(scenes):
    by_name = defaultdict(list)
    for path in scenes:
        by_name[Path(path).stem].append(path)
    for path, scene in scenes.items():
        for boundary in scene["routes"]:
            for key in ("load", "unload"):
                target = boundary[key]
                if target and target not in scenes and len(by_name.get(target, [])) != 1:
                    yield f"{path}:{boundary['line']} {key} のシーン {target} が一意に見つかりません。"
        for entry in scene["entries"]:
            target = entry["eventScenePath"]
            if target not in scenes:
                yield f"{path}:{entry['line']} eventScenePath にイベントシーンの完全パスを指定してください。現在 {target}"
            elif len(scenes[target]["playback"]) != 1:
                yield f"{path}:{entry['line']} {target} に ExpeditionEventPlayback3D を一つ配置してください。"


def writer_errors(flags):
    for item in flags:
        match = re.fullmatch(r"long-expedition\.(\d+)\.(first|second)", item["id"])
        if match:
            path = (REACHES / f"Reach{match[1]}.unity").as_posix()
            if not any(u["path"] == path and u["operation"] == "write" for u in item["uses"]):
                yield f"{path} で {item['id']} を立てる有効な呼び出しがありません。レバーの引数を確認してください。"


def add_areas(path, doc, areas, issues):
    seen = set()
    for row in rows(doc.text, "areas"):
        target, key = field(row, "scenePath"), field(row, "areaId")
        name = decode(field(row, "displayName"))
        line = doc.line + doc.text.count("\n", 0, doc.text.index(row))
        if not key or not name or (target, key) in seen or not all(positive(field(row, k)) for k in ("width", "height")):
            issues.append(f"{path}:{line} {target} の地図 ID {key}、重複、地名、範囲を確認してください。")
        seen.add((target, key))
        areas[target].append(dict(map=path, line=line, id=key, name=name))


def build(root):
    data = json.loads((root / check_flags.REGISTRY).read_text(encoding="utf-8-sig"))
    errors = check_flags.registry_errors(data, root)
    if errors:
        raise ValueError("\n".join(errors))
    flags = {x["id"]: dict(x, uses=[]) for x in data["flags"]}
    for family in data["families"]:
        flags[family["prefix"]] = dict(family, id=family["prefix"], uses=[])
    scenes = {}
    areas = defaultdict(list)
    events = []
    uses = []
    issues = []
    for file in check_flags.files_under(root, data["scanRoots"], check_flags.ASSET_SUFFIXES):
        path = file.relative_to(root).as_posix()
        text = file.read_text(encoding="utf-8-sig", errors="replace")
        if not text.startswith("%YAML"):
            continue
        uses_here, calls = check_flags.scan(text)
        if file.suffix != ".unity" and not (uses_here or calls):
            continue
        docs = list(records(text))
        starts = [doc.line for doc in docs]
        ids = {doc.id: doc for doc in docs}
        if file.suffix == ".unity":
            scene = scenes[path] = dict(path=path, routes=[], playback=[], entries=[], areas=[])
            for doc in docs:
                if doc.stripped:
                    continue
                if doc.kind == "AreaBoundaryTrigger3D":
                    scene["routes"].append(route(doc))
                    if message := barrier_error(doc.fields, ids):
                        issues.append(f"{path}:{doc.line} {message}")
                if doc.kind == "ExpeditionWorldMap3D":
                    add_areas(path, doc, areas, issues)
                if doc.kind == "ExpeditionEventPlayback3D":
                    scene["playback"].append(doc.line)
                if doc.kind == "ExpeditionEventEntry3D":
                    scene["entries"].append(dict(line=doc.line, eventScenePath=doc.fields.get("eventScenePath", ""),
                                                 completionFlag=doc.fields.get("completionFlag", "")))
        for call in calls:
            target = ref(call.target)[0]
            events.append(dict(path=path, line=call.line, event=call.event, method=call.method,
                               argument=decode(call.argument), enabled=call.enabled,
                               target=target, targetType=ids[target].kind if target in ids else ""))
        disabled = {c.argument_line for c in calls if not c.enabled}
        for number, key, scope, name in uses_here:
            doc = docs[bisect_right(starts, number) - 1]
            uses.append(check_flags.Use(path, number, key, scope))
            if key not in flags:
                family = check_flags.find_family(key, data["families"])
                flags[key] = dict(family or {"description": "未登録", "scope": scope}, id=key, uses=[])
            operation = "read"
            if name in check_flags.EVENT_SCOPES:
                operation = "disabled" if number in disabled else "write"
            if name == "completionFlag" and doc.kind == "ExpeditionEventEntry3D":
                operation = "read/write"
            flags[key]["uses"].append(dict(path=path, line=number, field=name, operation=operation))
    for target, entries in areas.items():
        if target not in scenes:
            issues.append(f"{entries[0]['map']} に記載の地図区画 {target} がありません。")
        else:
            scenes[target]["areas"] = entries
    issues.extend(check_flags.check(root, data, uses))
    issues.extend(event_errors(scenes))
    issues.extend(boundary_errors(scenes))
    issues.extend(writer_errors(flags.values()))
    return dict(scenes=list(scenes.values()), events=events, flags=list(flags.values()), issues=issues)


def search(data, query):
    if not query:
        return data
    query = query.casefold()

    def matches(value):
        if isinstance(value, dict):
            return any(matches(v) for v in value.values())
        if isinstance(value, list):
            return any(matches(v) for v in value)
        return isinstance(value, str) and query in value.casefold()

    # 地名からその場のイベントへ、フラグから参照元の区画へも移れるようにする。
    named = {s["path"] for s in data["scenes"] if any(
        matches(a["name"]) or matches(a["id"]) for a in s["areas"])}
    flags = [f for f in data["flags"] if matches(f)]
    ids = {f["id"] for f in flags}
    events = [e for e in data["events"] if matches(e) or e["argument"] in ids or e["path"] in named]
    related = {u["path"] for f in flags for u in f["uses"]} | {e["path"] for e in events}
    scenes = [s for s in data["scenes"] if matches(s) or s["path"] in related]
    return dict(scenes=scenes, events=events, flags=flags, issues=data["issues"])


def show(data):
    for scene in data["scenes"]:
        names = " / ".join(f"{a['name']} ({a['id']})" for a in scene["areas"])
        print(scene["path"], names)
        for r in scene["routes"]:
            print(f"  L{r['line']} 読込 {r['load'] or 'なし'}  退出 {r['unload'] or 'なし'}")
        for entry in scene["entries"]:
            print(f"  L{entry['line']} イベント {entry['eventScenePath']}  完了 {entry['completionFlag']}")
        for line in scene["playback"]:
            print(f"  L{line} ExpeditionEventPlayback3D")
    for f in data["flags"]:
        print(f"{f['id']} ({f['scope']}) {f['description']} {f.get('source', '')}".rstrip())
        for u in f["uses"]:
            print(f"  {u['operation']} {u['path']}:{u['line']} {u['field']}")
    for e in data["events"]:
        print(f"{e['path']}:{e['line']} {e['event']} → {e['targetType']}#{e['target']}.{e['method']}"
              f"({e['argument']})" + ("" if e["enabled"] else " 無効"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("query", nargs="?", default="", help="地名、シーン名、フラグ、関数名などの部分一致")
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--check", action="store_true", help="全体の不整合を検査して失敗時に終了コード 1 を返す")
    args = parser.parse_args()
    try:
        data = search(build(ROOT), args.query)
    except (ValueError, OSError) as error:
        if args.json:
            print(json.dumps({"error": str(error)}, ensure_ascii=False))
        else:
            print(error, file=sys.stderr)
        return 2
    if args.json:
        print(json.dumps(data, ensure_ascii=False))
    else:
        if not args.check or args.query:
            show(data)
        for issue in data["issues"]:
            print(issue, file=sys.stderr)
        print(f"シーン {len(data['scenes'])}、フラグと接頭辞 {len(data['flags'])}、UnityEvent 呼び出し {len(data['events'])}、"
              f"全体の不整合 {len(data['issues'])} 件")
    return int(args.check and bool(data["issues"]))


if __name__ == "__main__":
    sys.exit(main())
