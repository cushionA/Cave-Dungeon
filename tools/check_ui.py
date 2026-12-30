"""3D 遠征の UI Toolkit の読込先と要素名を Unity 起動前に照合する。"""

from __future__ import annotations

import argparse
import json
import re
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path
from urllib.parse import parse_qs, unquote, urlsplit

ROOT = Path(__file__).resolve().parents[1]

# アドレス定数の定義元と、そのテンプレートを操作するクラス。パス・GUID・要素名は実物から得る。
DOCUMENTS = "UI/ExpeditionDocumentTemplates3D.cs"
PREPARATION = "UI/ExpeditionLoadoutPanel3D.Preparation.cs"
SCREENS = {
    "HudAddress": (DOCUMENTS, ("ExpeditionHud3D",)),
    "CompanionSettingsAddress": (DOCUMENTS, ("CompanionAISettingsController",)),
    "SquadAddress": (DOCUMENTS, ("ExpeditionSquadPanel", "DrillChallengeView")),
    "k_MapAddress": ("Streaming/AddressableInitializer.cs", ("ExpeditionWorldMap3D",)),
    "TemplateAddress": ("UI/ExpeditionConfigPanel.cs", ("ExpeditionConfigPanel",)),
    "PreparationAddress": (PREPARATION, ("ExpeditionLoadoutPanel3D",)),
    "InventoryPageAddress": (PREPARATION, ("ExpeditionInventoryPage3D",)),
    "InventoryRowAddress": (PREPARATION, ("ExpeditionInventoryPage3D", "ExpeditionItemDisplay")),
}
GUID = re.compile(r"^guid:\s*([a-f0-9]{32})\s*$", re.M)
ENTRY = re.compile(r"^ *- m_GUID: ([a-f0-9]{32})\s*\n +m_Address: (.+)$", re.M)
LINK = re.compile(r"^ +- \{fileID: [1-9]\d*, guid: ([a-f0-9]{32})(?:, type: \d+)?\} *$", re.M)
URL = re.compile(r'''/\*.*?\*/|(?P<rule>@import\s+)?\burl\(\s*["']?(?P<url>[^"')]+?)["']?\s*\)|@import\s+["'](?P<sheet>[^"']+)["']''', re.S)
# コメントと文字列の中のコード例は照合しない。名前が確定する呼び出しだけを拾う。
CS = re.compile(
    r'''//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*' '''
    r'''|\bconst\s+string\s+(?P<key>\w+)\s*=\s*"(?P<address>[^"\\]+)"'''
    r'''|\b(?P<receiver>\w+)\s*\??\.\s*Q\s*(?:<\s*(?P<type>\w+)\s*>)?\s*\(\s*'''
    r'''(?:name\s*:\s*)?"(?P<name>[^"\\]*)"\s*(?=[,)])'''
    r'''|\b(?P<bind>Bind|BindVolume|BindEffect)\s*\(\s*"(?P<id>[^"\\]+)"\s*,''',
    re.S | re.X,
)


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8-sig") if path.is_file() else ""


def guid(path: Path) -> str | None:
    match = GUID.search(read(path.with_name(path.name + ".meta")))
    return match[1] if match else None


def included_addresses(root, errors):
    folder = root / "Assets/AddressableAssetsData"
    assets = {}
    for path in sorted(folder.rglob("*.asset")):
        if value := guid(path):
            if value in assets:
                errors.append(f"Addressables の GUID 重複 {value}: {assets[value]} / {path}")
            assets[value] = path

    def linked(text, field):
        block = re.search(rf"^{field}: *\n((?: +- .*\n?)*)", text, re.M)
        for value in LINK.findall(block[1] if block else ""):
            if value in assets:
                yield read(assets[value])

    # 残存ファイルや別のグループのスキーマからはアドレスを補わない。
    settings = read(folder / "AddressableAssetSettings.asset")
    addresses = defaultdict(list)
    for group in linked(settings, "  m_GroupAssets"):
        schemas = linked(group, r"  m_SchemaSet: *\n    m_Schemas")
        if any(re.search(r"^  m_IncludeInBuild: 1 *$", schema, re.M)
               and re.search(r"^  m_IncludeAddressInCatalog: 1 *$", schema, re.M) for schema in schemas):
            for value, address in ENTRY.findall(group):
                addresses[address.strip().strip('"')].append(value)
    return addresses


def collect_views(root: Path, ui: Path, errors: list[str]) -> dict:
    views = {}
    links = defaultdict(list)

    def reference(source, uri, suffixes=()):
        if uri == "unity-theme://default" and source.suffix == ".tss":
            return None
        try:
            parts = urlsplit(uri)
            if parts.scheme == "project" and parts.netloc == "database":
                target = root / unquote(parts.path.lstrip("/"))
            elif not parts.scheme and not parts.netloc:
                target = source.parent / unquote(parts.path)
            else:
                raise ValueError(uri)
            target = target.resolve()
        except (ValueError, OSError, RuntimeError):
            errors.append(f"{source.relative_to(root)}: 解決できない参照 {uri}")
            return None
        if (not target.is_relative_to(root / "Assets") or not target.is_file()
                or (suffixes and target.suffix.lower() not in suffixes)):
            errors.append(f"{source.relative_to(root)}: 参照先または拡張子を確認 {uri}")
            return None
        expected = parse_qs(parts.query).get("guid")
        if expected and expected != [guid(target)]:
            errors.append(f"{source.relative_to(root)}: 参照の GUID が .meta と異なります {uri}")
        return target

    for path in sorted(ui.rglob("*")):
        if path.suffix in (".uss", ".tss"):
            for match in URL.finditer(read(path)):
                if match["url"] or match["sheet"]:
                    imports = (".uss", ".tss") if match["rule"] or match["sheet"] else ()
                    reference(path, match["url"] or match["sheet"], imports)
        if path.suffix != ".uxml":
            continue
        try:
            tree = ET.parse(path)
        except ET.ParseError as exc:
            errors.append(f"{path.relative_to(root)}: UXML {exc}")
            continue
        if tree.getroot().tag.split("}")[-1] != "UXML":
            errors.append(f"{path.relative_to(root)}: ルートを UXML にしてください")
            continue
        elements = defaultdict(list)
        templates = {}
        instances = []
        for node in tree.iter():
            kind = node.tag.split("}")[-1]
            name = node.get("name")
            if kind in ("Template", "Style"):
                extensions = (".uxml",) if kind == "Template" else (".uss",)
                target = reference(path, node.get("src", ""), extensions)
                if kind == "Template":
                    if not name or name in templates:
                        errors.append(f"{path.relative_to(root)}: テンプレート名が未指定または重複 {name}")
                    templates[name] = target
                continue
            if kind == "Instance":
                kind = "TemplateContainer"
                instances.append(node.get("template"))
            if name:
                elements[name].append(kind)
        views[path] = elements
        for name in instances:
            if not name or name not in templates:
                errors.append(f"{path.relative_to(root)}: 未定義のテンプレート {name}")
            elif templates[name]:
                links[path].append(templates[name])

    def expand(path, parents):
        if path in parents:
            errors.append(f"{path.relative_to(root)}: テンプレート参照が循環しています")
            return {}
        result = defaultdict(list)
        result.update({name: kinds[:] for name, kinds in views[path].items()})
        for child in links[path]:
            if child not in views:
                errors.append(f"{path.relative_to(root)}: 読み取れないテンプレート {child.relative_to(root)}")
                continue
            for name, kinds in expand(child, parents | {path}).items():
                result[name].extend(kinds)
        return result

    return {path: expand(path, set()) for path in views}


def queries(source, controller, key):
    for m in CS.finditer(source):
        line = source.count("\n", 0, m.start()) + 1
        if m["name"] is not None:
            # HUD が別の画面で動的に作るミニマップなどをパネル全体から探す箇所。
            if controller == "ExpeditionHud3D" and m["receiver"] == "visualTree":
                continue
            if controller == "ExpeditionInventoryPage3D":
                row = m["receiver"] in ("instance", "row")
                if row != (key == "InventoryRowAddress"):
                    continue
            yield line, m["name"], m["type"] or "VisualElement"
        elif m["bind"] and controller == "ExpeditionConfigPanel":
            kind = {"Bind": "Button", "BindEffect": "Toggle", "BindVolume": "SliderInt"}[m["bind"]]
            yield line, m["id"], kind
            if m["bind"] == "BindVolume":
                yield line, m["id"] + "-value", "Label"


def check(root: Path, element: str | None = None) -> dict:
    root = root.resolve()
    ui = root / "Assets/MyAsset/UI"
    runtime = root / "Assets/MyAsset/Runtime"
    errors = []
    views = collect_views(root, ui, errors)
    theme = ui / "GameRuntimeTheme.tss"
    settings = ui / "GamePanelSettings.asset"
    assigned = re.search(r"^ +themeUss: \{fileID: -?[1-9]\d*, guid: ([a-f0-9]{32})\b", read(settings), re.M)
    if not assigned or not theme.is_file() or assigned[1] != guid(theme):
        errors.append(f"{settings.relative_to(root)}: {theme.name} の参照、fileID、GUID を確認してください")
    matches = []
    by_guid = defaultdict(list)
    for path in views:
        if value := guid(path):
            by_guid[value].append(path)
    addresses = included_addresses(root, errors)
    screens = []
    count = 0
    for key, (source, controllers) in SCREENS.items():
        definitions = [m["address"] for m in CS.finditer(read(runtime / source)) if m["key"] == key]
        if len(definitions) != 1:
            errors.append(f"{source}: アドレス定数 {key} を確認してください")
            continue
        address = definitions[0]
        ids = addresses[address]
        if not ids:
            errors.append(f"{source}: {key}={address} がカタログにありません。AddressableAssetSettings のグループ登録、"
                          "IncludeInBuild と IncludeAddressInCatalog を確認してください")
            continue
        if len(ids) != 1 or len(by_guid[ids[0]]) != 1:
            errors.append(f"{source}: {key}={address} の登録と UXML の GUID を確認してください {ids}")
            continue
        path = by_guid[ids[0]][0]
        view = str(path.relative_to(root))
        screens.append({"address": address, "uxml": view, "controllers": controllers})
        for controller in controllers:
            files = sorted(p for p in (runtime / "UI").glob(controller + ".*") if p.suffix == ".cs")
            if not files:
                errors.append(f"{view}: コントローラー {controller} が見つかりません")
            for script in files:
                for line, name, kind in queries(read(script), controller, key):
                    if name == element:
                        matches.append({"address": address, "uxml": view, "name": name, "type": kind,
                                        "script": str(script.relative_to(root)), "line": line})
                    count += 1
                    found = views[path].get(name, [])
                    if len(found) != 1 or (kind != "VisualElement" and kind not in found):
                        errors.append(f"{script.relative_to(root)}:{line}: {view} で {name} ({kind}) が"
                                      f"一意に見つかりません。候補 {found}")
    return {"uxml": len(views), "screens": screens, "queries": count, "matches": matches, "errors": errors}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--json", action="store_true", help="アドレスと対応する UXML、検査結果を JSON で表示")
    parser.add_argument("--element", help="指定した要素名を使う C# の位置を追加表示")
    args = parser.parse_args()
    result = check(ROOT, args.element)
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
    else:
        print(f"UI: UXML {result['uxml']}件、アドレス {len(result['screens'])}件、"
              f"要素照合 {result['queries']}件、エラー {len(result['errors'])}件")
        for row in result["matches"]:
            print(f"{row['script']}:{row['line']}  {row['name']} ({row['type']})  {row['address']}  {row['uxml']}")
        for error in result["errors"]:
            print(error)
    return int(bool(result["errors"]))


if __name__ == "__main__":
    raise SystemExit(main())
