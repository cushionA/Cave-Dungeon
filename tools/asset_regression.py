"""素材IDまたは2つのコミットから、既存のUnityテストを調べる（読み取り専用）。"""
import argparse
from collections import Counter, defaultdict, deque
from contextlib import contextmanager
import hashlib
import json
from pathlib import Path
import re
import subprocess
import tarfile
import tempfile
import xml.etree.ElementTree as ET

from asset_impact import AssetIndex, REFERENCE, ROOT, project_files, report


def git(root, *args):
    return subprocess.check_output(["git", *args], cwd=root).decode()


@contextmanager
def snapshot(root, commit):
    # 古い版のスクリプトやGitフックを実行せず、削除前の参照を含む同一版のデータを読む。
    with tempfile.TemporaryDirectory() as temp:
        dest = Path(temp)
        inputs = ["Assets", "designs", "ProjectSettings"]
        if git(root, "ls-tree", "--name-only", commit, "--", "tools").strip():
            inputs.append("tools")
        with subprocess.Popen(["git", "archive", "--format=tar", commit, "--", *inputs],
                              cwd=root, stdout=subprocess.PIPE) as proc:
            with tarfile.open(fileobj=proc.stdout, mode="r|") as archive:
                for entry in archive:
                    if not entry.isfile():
                        continue
                    path = dest / entry.name
                    if not path.resolve().is_relative_to(dest):
                        raise ValueError(entry.name)
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_bytes(archive.extractfile(entry).read())
            proc.stdout.read()
            if proc.wait():
                raise ValueError(f"{commit} の展開に失敗しました")
        yield dest


def files(root, name):
    return json.loads((root / "designs" / name).read_text(encoding="utf-8-sig"))


def fixtures(root, name):
    path = root / name
    if not path.resolve().is_relative_to(root / "Assets/Tests") or not path.is_file():
        return
    mode = next((m for m in ("PlayMode", "EditMode") if m in path.parts), None)
    if not mode or path.suffix != ".cs":
        return
    code = path.read_text(encoding="utf-8-sig")
    code = re.sub(r'//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"', '', code, flags=re.S)
    namespace = re.findall(r'\bnamespace\s+([\w.]+)', code)
    if len(namespace) > 1:
        return
    # partialや同じファイルの補助型があるため、テスト属性を持つクラスの宣言を読む。
    for match in re.finditer(r'\bclass\s+(\w+)\s*[^;{}]*\{', code):
        depth = 1
        for token in re.finditer(r'[{}]|\[\s*(?:[\w.]+\.)?(?:UnityTest|Test(?:Case(?:Source)?)?)(?:Attribute)?\b',
                                 code[match.end():]):
            if token[0] == "{":
                depth += 1
            elif token[0] == "}":
                depth -= 1
                if depth == 0:
                    break
            elif depth == 1:
                yield mode, ".".join([*namespace, match[1]])
                break


def dependencies(index):
    edges = defaultdict(list)
    for name, uses in index.refs.items():
        for ref in uses:
            edges[name].append((ref["file"], f'{ref["file"]}:{ref["line"]}'))
    for name in index.guid:
        for number, line in enumerate((index.root / (name + ".meta")).read_bytes().splitlines(), 1):
            for ref in REFERENCE.finditer(line):
                source = index.paths.get(ref[1].decode().lower())
                if source and source != name:
                    edges[source].append((name, f"{name}.meta:{number}"))
    for name, addresses in index.addresses.items():
        for row in addresses:
            edges[row["file"]].append((name, f'{row["address"]} → {name}'))
    return edges


def routes(edges, change):
    source = change.removesuffix(".meta")
    paths = {source: [change]}
    queue = deque([source])
    while queue:
        name = queue.popleft()
        for target, label in edges[name]:
            if target not in paths:
                paths[target] = [*paths[name], label]
                queue.append(target)
    return paths


def select(index, changes, test_root, *, head_paths=None, asset_id=None):
    root = index.root
    edges = dependencies(index)
    rows = files(root, "asset-manifest.json")
    features, direct, manifest = defaultdict(set), defaultdict(set), defaultdict(list)
    paths = {}
    changed_files = {name.removesuffix(".meta") for name in changes}
    for row in rows:
        source = row.get("placeholder" if row.get("status") == "pending" else "path")
        if source:
            manifest[source].append(row)
        elif row.get("status") == "pending":
            # シーン内の目印には独立した素材ファイルがない。別素材から辿っただけの
            # シーンはここに含めず、ID 指定時も同居する別の目印と区別する。
            target = row.get("target", {}).get("file")
            if target in changed_files and (asset_id is None or row["id"] == asset_id):
                manifest[target].append(row)
    for entry in files(root, "call-paths.json"):
        path = entry["path"]
        key = entry["feature"] + "/" + path["key"]
        paths[key] = path
        features[entry["feature"]].add(key)
        for name in {s["file"] for s in path["steps"]} | set(path.get("verification_hashes", {})):
            if name not in path.get("tests", []):
                direct[name].add(key)

    review, scenes, reasons, addresses = set(), set(), defaultdict(list), {}
    for change in sorted(changes):
        chain = routes(edges, change)
        if change.removesuffix(".meta") not in index.guid:
            review.add(f"{change} は索引外。削除・改名・GUIDやフォルダ設定を確認")
        if change.startswith("Assets/AddressableAssetsData/"):
            review.add(f"{change} の動的ロード・グループ共通設定を確認")
        matched = False
        for name, route in chain.items():
            if name in index.addresses:
                addresses[name] = index.addresses[name]
                review.add("Addressables の動的な文字列参照は追跡不可")
            if name.endswith(".unity"):
                scenes.add(name)
                if not direct[name]:
                    review.add(f"経路未登録のシーン {name}")
            for key in sorted(direct[name]):
                reasons[key].append(dict(via=route, file=name))
                matched = True
            for row in manifest[name]:
                if not features[row.get("feature")]:
                    review.add(f'{row["id"]} の機能は未登録')
                for key in sorted(features[row.get("feature")]):
                    reasons[key].append(dict(via=route, id=row["id"]))
                    matched = True
        if not matched:
            review.add(f"{change} は機能経路未登録。広い回帰を維持")

    candidates, filters, hashes, names = defaultdict(set), defaultdict(set), {}, {}
    first = defaultdict(set)
    for key in sorted(reasons):
        path = paths[key]
        saved = path.get("verification_hashes") or {}
        if not saved or path.get("connection_status") != "connected":
            review.add(f"{key} 接続・検証記録を確認")
        for name, expected in saved.items():
            if name not in hashes:
                file = root / name
                hashes[name] = (hashlib.sha256(file.read_bytes()).hexdigest()
                                if file.is_file() and file.resolve().is_relative_to(root) else None)
            if not hashes[name] or hashes[name] != expected:
                review.add(f"{key} 検証後の差分または未確認ファイルあり")
                break
        if not path.get("tests"):
            review.add(f"{key} テスト未登録")
        for test in path.get("tests", []):
            # 削除前の経路でも実行するのは head のテスト。旧パスが別の型に再利用される場合がある。
            guid = index.guid.get(test)
            if head_paths is not None and guid:
                destination = head_paths.get(guid)
                if not destination:
                    review.add(f"{test} の GUID が head にないため移動・削除を確認。広い回帰を維持")
                    continue
                if destination != test:
                    review.add(f"{key} テスト移動 {test} → {destination}。head のクラスを使用")
                    test = destination
            if test not in names:
                names[test] = list(fixtures(test_root, test))
            if not names[test]:
                review.add(f"{test} head側のUnityテスト名を確認")
            for mode, fixture in names[test]:
                candidates[fixture].add(key)
                filters[mode].add(fixture)
                if any(len(reason["via"]) == 1 for reason in reasons[key]):
                    first[mode].add(fixture)
    version = (root / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    return dict(unity=version, changes=sorted(changes), scenes=sorted(scenes), addresses=addresses,
                reaches=sum(bool(re.fullmatch(r"Assets/Scenes/LongExpedition/Reach\d+\.unity", p)) for p in index.guid),
                reasons=dict(reasons), review=sorted(review),
                directFilters={mode: ";".join(sorted(values)) for mode, values in first.items()},
                candidates={name: sorted(keys) for name, keys in sorted(candidates.items())},
                filters={mode: ";".join(sorted(values)) for mode, values in filters.items()})


def compare(root, base, head):
    old, new = [git(root, "rev-parse", "--verify", "--end-of-options", ref + "^{commit}").strip()
                for ref in (base, head)]
    changes = git(root, "diff", "--no-renames", "--name-only", "-z", old, new, "--", "Assets").split("\0")[:-1]
    with snapshot(root, old) as before, snapshot(root, new) as after:
        reports = []
        for commit, directory in ((new, after), (old, before)):
            index = AssetIndex(directory, [m.relative_to(directory) for m in (directory / "Assets").rglob("*.meta")])
            if directory == after:
                head_paths = index.paths
            selected = [name for name in changes if (directory / name).is_file()]
            data = select(index, selected, after, head_paths=head_paths)
            del index  # 大きな参照グラフは同時に保持しない。
            data.update(commit=commit, source="git archive", testCommit=new)
            for name in set(changes) - set(selected):
                if not (before / name).is_file() and not (after / name).is_file():
                    data["review"].append(f"{name} 通常ファイル外")
            reports.append(data)
        return reports[::-1]  # 表示順は base → head。


def results(reports, xml_files):
    counts = {fixture: Counter() for data in reports for fixture in data["candidates"]}
    for xml in xml_files:
        for case in ET.parse(xml).iter("test-case"):
            name = case.get("classname")
            if name in counts:
                counts[name][case.get("result", "Unknown")] += 1
    return counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("id", nargs="?")
    parser.add_argument("--base")
    parser.add_argument("--head")
    parser.add_argument("--results", type=Path, action="append", default=[], help="Unityの結果XML（複数指定可）")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    if bool(args.id) == bool(args.base) or args.head and not args.base:
        parser.error("素材ID または --base REV [--head REV] を指定してください")
    try:
        if args.id:
            rows = files(ROOT, "asset-manifest.json")
            row = next((r for r in rows if r["id"] == args.id), None)
            if not row:
                parser.error(f"未登録の素材ID {args.id}")
            index = AssetIndex(ROOT, project_files(ROOT))
            source = report(index, rows, row)["current"] or row.get("target", {}).get("file")
            if not source:
                parser.error(f"{args.id} 素材・配置先不明。広い回帰を維持")
            data = select(index, [source], ROOT, asset_id=args.id)
            data.update(commit=git(ROOT, "rev-parse", "HEAD").strip(), source="worktree", id=args.id,
                        dirty=bool(git(ROOT, "status", "--porcelain", "--", "Assets", "designs", "ProjectSettings")))
            reports = [data]
        else:
            reports = compare(ROOT, args.base, args.head or "HEAD")
        counts = results(reports, args.results)
    except (OSError, ValueError, KeyError, ET.ParseError, subprocess.CalledProcessError, tarfile.TarError) as e:
        parser.error(f"{e}。索引を作成できないため広い回帰を維持")
    filters = {mode: ";".join(sorted({name for r in reports if mode in r["filters"]
                                     for name in r["filters"][mode].split(";")}))
               for mode in ("EditMode", "PlayMode")}
    limit = "静的参照候補のみ。動的参照・Git対象外・Player同梱・結果XMLの版と全件実行は別途確認。既存ゲートを維持"
    if args.json:
        print(json.dumps(dict(reports=reports, filters=filters, results=counts, limit=limit),
                         ensure_ascii=False, indent=2))
        return
    print(limit)
    for data in reports:
        print(data["source"], data["commit"], "変更あり" if data.get("dirty") else "", "Unity", data["unity"],
              f'区画数 {data["reaches"]}', "変更", *data["changes"])
        print("影響候補シーン", *data["scenes"])
        for mode, direct in data["directFilters"].items():
            print("素材・機能からの直接候補", mode, f"UNITY_TEST_FILTER='{direct}'")
        for key, reasons in data["reasons"].items():
            print(key, " / ".join(" → ".join(reason["via"]) + " " + reason.get("id", "") for reason in reasons))
        for fixture, keys in data["candidates"].items():
            print(fixture, "←", ", ".join(keys))
        for warning in data["review"]:
            print("要確認", warning)
    for mode, names in filters.items():
        if names:
            print("広い候補", mode, f"UNITY_TEST_FILTER='{names}'")
    for fixture, values in counts.items():
        print(fixture, dict(values) if values else "実行結果なし")
    if not counts:
        print("候補を特定できません。広い回帰を維持")


if __name__ == "__main__":
    main()
