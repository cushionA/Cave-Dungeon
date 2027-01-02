"""素材台帳と Git 管理対象の Unity 参照を結ぶ。走査結果は保存しない。"""
import argparse
from collections import defaultdict
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import unquote

from check_build_placeholders import GUID, REFERENCE, ADDRESSABLE_ENTRY, ADDRESSABLE_ADDRESS

ROOT = Path(__file__).resolve().parents[1]
AUDIO = {".wav", ".mp3", ".ogg", ".aif", ".aiff", ".flac", ".xm", ".mod", ".it", ".s3m"}
LOCAL_ID = re.compile(rb"fileID: *(-?\d+), *$")
VISUAL_FIELD = re.compile(rb"(?m)^ +visualPrefabReference: *\r?\n +\Z")
STYLES = re.compile(r"""(?:src\s*=\s*|url\(\s*|@import\s+(?!url\())["']?(?:project://database/)?([^"'?#)<>]+)""")


def yaml_bytes(path):
    with path.open("rb") as stream:
        prefix = stream.read(8)
        if not prefix.removeprefix(b"\xef\xbb\xbf").startswith(b"%YAML"):
            return b""
        return prefix + stream.read()


def git_assets(root):
    data = subprocess.check_output(["git", "ls-files", "-co", "--exclude-standard", "-z", "--", "Assets"], cwd=root)
    return [Path(name) for name in data.decode().split("\0") if name]


def project_files(root=None):
    return [path for path in git_assets(root or ROOT) if path.suffix == ".meta"]


class AssetIndex:
    def __init__(self, root, metas, *, saved=None):
        self.root = root
        self.guid = {}
        self.paths = {}
        self.refs = defaultdict(list)
        self.missing = {}
        self.previous = {guid: name for name, guid in (saved or {}).items()}
        self.unresolved = defaultdict(list)
        self.visual_uses = defaultdict(int)
        self.addresses = defaultdict(list)
        self.yaml = set()
        for meta in sorted(metas):
            source = root / meta
            path = meta.with_suffix("").as_posix()
            if not source.is_file() or (root / path).is_dir():
                continue
            match = GUID.search(source.read_bytes())
            if not match:
                continue
            guid = match[1].decode().lower()
            if not (root / path).is_file():
                self.missing[guid] = path
                continue
            if guid in self.paths:
                raise ValueError(f"GUID 重複 {guid}: {self.paths[guid]} / {path}")
            self.paths[guid] = path
            self.guid[path] = guid
        for path in self.guid:
            ext = Path(path).suffix
            if ext in (".uxml", ".uss", ".tss"):
                text = (root / path).read_text(encoding="utf-8-sig")
                text = re.sub(r"/\*.*?\*/|<!--.*?-->", lambda m: "\n" * m[0].count("\n"), text, flags=re.S)
                for i, line in enumerate(text.splitlines(), 1):
                    for url in STYLES.findall(line):
                        url = unquote(url.strip())
                        target = Path(url) if url.startswith("Assets/") else Path(path).parent / url
                        target = (root / target).resolve()
                        if target.is_relative_to(root):
                            name = target.relative_to(root).as_posix()
                            if name not in self.guid and (name in (saved or {}) or name in self.missing.values()):
                                self.unresolved[path].append((i, name))
                            self.add(name, path, i, None)
            else:
                self.scan_yaml(path)

    def add(self, target, path, line, local_id):
        if target in self.guid and target != path:
            self.refs[target].append(dict(file=path, line=line, localId=local_id))

    def scan_yaml(self, path):
        data = yaml_bytes(self.root / path)
        if not data:
            return
        self.yaml.add(path)
        if path.startswith("Assets/AddressableAssetsData/AssetGroups/"):
            entries = list(ADDRESSABLE_ENTRY.finditer(data))
            for i, entry in enumerate(entries):
                end = entries[i + 1].start() if i + 1 < len(entries) else len(data)
                block = data[entry.end():end].decode().replace("\r\n", "\n")
                match = ADDRESSABLE_ADDRESS.search(block)
                labels = []
                for label in block.partition("\n    m_SerializedLabels:\n")[2].splitlines():
                    if not label.startswith("    - "):
                        break
                    labels.append(label[6:].strip().strip("\"'"))
                key = self.paths.get(entry[1].strip().decode().lower())
                if key:
                    self.addresses[key].append(dict(group=Path(path).stem, file=path, labels=labels,
                                                    line=data.count(b"\n", 0, entry.start()) + 1,
                                                    address=match[1].strip().strip("\"'") if match else None))
        previous, line = 0, 1
        for match in REFERENCE.finditer(data):
            line += data.count(b"\n", previous, match.start())
            previous = match.start()
            guid = match[1].decode().lower()
            target = self.paths.get(guid)
            local = LOCAL_ID.search(data[max(0, previous - 56):previous])
            if not target:
                missing = self.missing.get(guid) or self.previous.get(guid)
                if missing or local and local[1] == b"8300000":
                    self.unresolved[path].append((line, f"{missing or 'AudioClip'} (GUID {guid})"))
            if target:
                self.add(target, path, line, local[1].decode() if local else None)
                if (target != path and target.endswith(".prefab") and path.endswith((".unity", ".prefab"))
                        and match[0].startswith(b"m_AssetGUID:")
                        and VISUAL_FIELD.search(data[max(0, previous - 128):previous])):
                    self.visual_uses[target] += 1

    def scenes(self, path):
        visited, queue = set(), [path]
        while queue:
            item = queue.pop()
            if item and item not in visited:
                visited.add(item)
                queue.extend(ref["file"] for ref in self.refs.get(item, []))
        return sorted(item for item in visited if item.endswith(".unity"))


def suggestion(index, path, refs, addresses):
    if not addresses:
        return None
    if path.endswith((".anim", ".mat")):
        return dict(route="promote", next="同形式の候補を用意し、promote のプレビューで全参照先と互換性を確認")
    if (path.endswith(".prefab") and refs and index.visual_uses[path] == len(refs)
            and any("combat-presentation" in entry["labels"] for entry in addresses)):
        return dict(route="visual", next="visual で外見を比較し、create_visual で作った候補を promote でプレビュー")
    return None


def report(index, rows, row):
    pending = row.get("status") == "pending"
    path = row.get("placeholder" if pending else "path")
    target = row.get("target", {})
    refs = index.refs.get(path, [])
    addresses = index.addresses.get(path, [])
    hint = suggestion(index, path, refs, addresses) if pending and path else None
    dependents = [item["id"] for item in rows if item != row and path and
                  (item.get("target", {}).get("file") == path or item.get("path") == path
                   or item.get("status") == "pending" and item.get("placeholder") == path)]
    warnings = []
    if (row.get("status") != "file" and not (hint and not target)
            and not all(target.get(k) for k in ("file", "component", "object", "property"))):
        warnings.append("manual")
    if path and path not in index.guid:
        warnings.append("not-indexed")
    if pending and path:
        if addresses:
            warnings.append("addressable")
        if dependents:
            warnings.append("dependent-rows")
        if len(refs) > 1:
            warnings.append("shared")
        if target.get("file") and not any(use["file"] == target["file"] for use in refs):
            warnings.append("check-target")
    data = dict(row)
    if hint:
        data["suggestion"] = hint
    if "binding" in data:
        data["binding"] = dict(data["binding"], localId=str(data["binding"]["localId"]))
    return dict(**data, current=path, guid=index.guid.get(path), references=refs, addresses=addresses,
                scenes=index.scenes(path or target.get("file")), dependentIds=dependents, warnings=warnings)


def fingerprint(path):
    def digest(file):
        with file.open("rb") as stream:
            hasher = hashlib.sha256()
            for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                hasher.update(chunk)
            return hasher.digest()
    return hashlib.sha256(digest(path) + digest(Path(str(path) + ".meta"))).hexdigest()


def audit(index, rows):
    """同一欄の証明は Unity で行う。ハッシュ差分は別欄の編集でも発生する。"""
    errors, review = [], []
    hashes = {}
    shared = defaultdict(list)
    for row in rows:
        if row["status"] != "placed":
            continue
        key = row["id"]
        saved = row.get("binding")
        if not saved:
            review.append(f"{key} 未検証（binding なし）")
            continue
        path, target = row["path"], row["target"]["file"]
        if index.guid.get(path) != saved["guid"] or target not in index.guid:
            errors.append(f"{key} GUID または対象不一致 {path} → {target}（Git 対象外も確認）")
            continue
        refs = [r for r in index.refs.get(path, []) if r["file"] == target]
        if target not in index.yaml or any(r["localId"] is None for r in refs):
            review.append(f"{key} Unity で参照を確認 {target}")
        elif not any(r["localId"] == str(saved["localId"]) for r in refs):
            errors.append(f"{key} 保存時の GUID / localId の組がない {target}")
        else:
            shared[path, target, str(saved["localId"])].append(key)
        for field, name in (("assetHash", path), ("targetHash", target)):
            if name not in hashes:
                hashes[name] = fingerprint(index.root / name)
            if saved[field] != hashes[name]:
                review.append(f"{key} {field} 変更 {name}")
    # 同一ファイルの別欄を一件の参照で重複して確認済みにしない。
    for (path, target, local_id), keys in shared.items():
        if len(keys) < 2:
            continue
        found = sum(ref["file"] == target and ref["localId"] == local_id for ref in index.refs[path])
        if found < len(keys):
            errors.append(f"{', '.join(keys)} 共有参照不足 {found}/{len(keys)} "
                          f"{path} (localId {local_id}) → {target}")
    return errors, review


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("query", nargs="?", default="", help="ID、機能、種類、ファイル名、区画、GUID、説明の部分一致")
    parser.add_argument("--check", action="store_true", help="仮素材の代表欄、配置済み binding とファイルを照合")
    parser.add_argument("--files", action="store_true", help="未登録の素材もパス・GUID で検索")
    parser.add_argument("--status", choices=["pending", "placed"])
    parser.add_argument("--warning", help="確認項目。manual は代表欄の情報不足、addressable は直接登録")
    parser.add_argument("--candidate", action="store_true", help="登録済みの交換候補のみ。適用前に promote で要確認")
    parser.add_argument("--html", type=Path, help="絞り込み結果を新規の単独 HTML ファイルに保存")
    parser.add_argument("--json", action="store_true", help="参照行と影響シーンを含む全結果")
    args = parser.parse_args()
    if args.candidate and (args.check or args.files or args.status == "placed"):
        parser.error("--candidate は差し替え待ちの台帳を検索するときに指定してください")
    if args.html and (args.json or args.check or args.html.suffix.lower() != ".html"):
        parser.error("--html には新規 .html を指定し、--json と --check は外してください")
    rows = json.loads((ROOT / "designs/asset-manifest.json").read_text(encoding="utf-8-sig"))
    index = AssetIndex(ROOT, project_files())
    if args.check:
        import asset_targets
        errors, review = audit(index, rows)
        errors.extend(asset_targets.check(index, rows))
        count = sum("binding" in item for item in rows)
        targets = sum(item["status"] == "pending" and "target" in item for item in rows)
        if args.json:
            print(json.dumps(dict(targets=targets, bindings=count, errors=errors, review=review), ensure_ascii=False))
        else:
            print(f"台帳 {len(rows)} 件、代表欄と目印 {targets} 件、保存済み参照 {count} 件、エラー {len(errors)} 件、要確認 {len(review)} 件")
            for message in errors + review:
                print(message)
        return int(bool(errors))
    candidates = rows
    if args.files:
        candidates = [dict(id=guid, path=path, type=Path(path).suffix, status="file")
                      for path, guid in index.guid.items() if args.query.casefold() in (path + guid).casefold()]
    elif any(item["id"] == args.query for item in rows):
        candidates = [item for item in rows if item["id"] == args.query]
    results = []
    for row in candidates:
        if args.status and row["status"] != args.status:
            continue
        data = report(index, rows, row)
        if args.candidate and not data.get("suggestion"):
            continue
        if args.warning and args.warning not in data["warnings"]:
            continue
        if args.query.casefold() in json.dumps(data, ensure_ascii=False).casefold():
            results.append(data)
    if args.html:
        from asset_report import build_html
        html = build_html(results)
        with args.html.open("x", encoding="utf-8") as stream:
            stream.write(html)
        print(f"{args.html} に {len(results)} 件を保存しました。")
    elif args.json:
        print(json.dumps(results, ensure_ascii=False, indent=2))
    else:
        print(f"{len(results)} 件（参照数はテキスト上の出現数）")
        for item in results:
            print(item["id"], item["type"], item.get("priority", ""), item["status"],
                  f"参照{len(item['references'])} / シーン{len(item['scenes'])}",
                  ",".join(item["warnings"]), item["current"] or item.get("target", {}).get("object", ""),
                  item.get("suggestion", {}).get("route", ""))
        if len(results) == 1:
            print(json.dumps(results[0], ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, KeyError, subprocess.CalledProcessError) as exc:
        sys.exit(f"素材を照合できません: {exc}")
