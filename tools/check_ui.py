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
    "InventoryRowAddress": (PREPARATION, ("ExpeditionInventoryPage3D",)),
}
GUID = re.compile(r"^guid:\s*([a-f0-9]{32})\s*$", re.M)
ENTRY = re.compile(r"^ *- m_GUID: ([a-f0-9]{32})\s*\n +m_Address: (.+)$", re.M)
LINK = re.compile(r"^ +- \{fileID: [1-9]\d*, guid: ([a-f0-9]{32})(?:, type: \d+)?\} *$", re.M)
URL = re.compile(r'''/\*.*?\*/|(?P<rule>@import\s+)?\burl\(\s*["']?(?P<url>[^"')]+?)["']?\s*\)|@import\s+["'](?P<sheet>[^"']+)["']''', re.S)
# コメントと文字列の中のコード例は照合しない。名前が確定する呼び出しだけを拾う。
NON_CODE = re.compile(r'''//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*' ''', re.S | re.X)
CS = re.compile(
    NON_CODE.pattern + r'''|\bconst\s+string\s+(?P<key>\w+)\s*=\s*"(?P<address>[^"\\]+)"'''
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


def collect_views(root: Path, ui: Path, errors: list[str]):
    buttons = defaultdict(set)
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
                if kind == "Button" and node.get("enabled", "true").lower() != "false" and not (
                        node.get("picking-mode") == "Ignore" and node.get("focusable") == "false"):
                    buttons[path].add(name)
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
            buttons[path].update(buttons[child])
        return result

    return {path: expand(path, set()) for path in views}, buttons


# 現行の書き方だけを対象にする。コメントや文字列に書いた登録例は処理と見なさない。
BUTTON = re.compile(r'\b(?:(\w+)\s*=\s*)?(\w+)\s*\??\.\s*Q\s*<\s*Button\s*>\s*\(\s*(?:name\s*:\s*)?"([^"]+)"\s*\)')
CLICK = r'\s*\.\s*(?:clicked\s*\+=|RegisterCallback\s*<\s*(?:ClickEvent|NavigationSubmitEvent)\s*>\s*\()\s*(?!\s*null\b)'


def button_code(text):
    def mask(m):
        return m[0] if re.fullmatch(r'"[\w-]+"', m[0]) else " "
    return NON_CODE.sub(mask, text)


def block_tail(code, start):
    depth = 0
    for brace in re.finditer(r"[{}]", code[start:]):
        depth += 1 if brace[0] == "{" else -1
        if depth < 0:
            return code[start:start + brace.start()]
    return code[start:]


def binds_click(code, method):
    match = re.search(rf"\bvoid\s+{method}\s*\(\s*Button\s+(\w+)[^)]*\)\s*\{{", code)
    return bool(match and re.search(rf"\b{match[1]}{CLICK}", block_tail(code, match.end())))


def belongs_to_screen(controller, key, receiver):
    # HUD が別画面から探すミニマップと、一覧行専用のテンプレートを分ける。
    if controller == "ExpeditionHud3D":
        return receiver != "visualTree"
    if controller == "ExpeditionInventoryPage3D":
        return (receiver in ("instance", "row")) == (key == "InventoryRowAddress")
    return True


def button_handlers(controller, key, code, runtime):
    """この画面の Button 取得と購読を対にする。フィールドは partial をまたいで探す。"""
    bound = set()
    helpers = [name for name in ("Bind", "RegisterClick") if binds_click(code, name)]
    for query in BUTTON.finditer(code):
        var, receiver, name = query.groups()
        if not belongs_to_screen(controller, key, receiver):
            continue
        if re.match(CLICK, code[query.end():]):
            bound.add(name)
        elif var:
            # 同じブロックで別のボタンを代入した後の購読は、前のボタンには届かない。
            tail = block_tail(code, query.end())
            overwrite = re.search(rf"(?:^|;)\s*{var}\s*=\s*\w+\s*\??\.\s*Q\s*<\s*Button\s*>", tail)
            scope = code if var.startswith("_") else tail
            if overwrite:
                scope = tail[:overwrite.start()]
            if re.search(rf"\b{var}{CLICK}", scope) or any(
                    re.search(rf"\b{helper}\s*\(\s*{var}\s*,(?!\s*null\b)", scope) for helper in helpers):
                bound.add(name)
        elif re.search(r"\bExpeditionItemDisplay\.BindModeButton\s*\(\s*$", code[:query.start()]):
            item = button_code(read(runtime / "UI/ExpeditionItemDisplay.cs"))
            if binds_click(item, "BindModeButton"):
                bound.add(name)

    # 設定の名前経由の Bind と、表・タブから名前を組み立てる二箇所。
    if controller == "ExpeditionConfigPanel" and "Bind" in helpers:
        lookup = re.search(r"\b(\w+)\s*=\s*\w+\.Q<Button>\(\s*id\s*\)", code)
        if lookup and re.search(rf"\bBind\s*\(\s*{lookup[1]}\s*,\s*action\s*\)", block_tail(code, lookup.end())):
            bound.update(re.findall(r'\bBind\s*\(\s*"([\w-]+)"\s*,(?!\s*null\b)', code))
            if re.search(r"\bBind\s*\(\s*choice\.id\s*,(?!\s*null\b)", code):
                bound.update(re.findall(r'\(\s*-?\d+\s*,\s*"(config-fps-[\w-]+)"\s*\)', code))
    if controller == "ExpeditionLoadoutPanel3D":
        tab = re.search(r'(\w+)\s*=\s*\w+\.Q<Button>\(\s*"prep-tab-"\s*\+\s*id\s*\)', code)
        if tab and re.search(rf"\b{tab[1]}{CLICK}", block_tail(code, tab.end())):
            for suffix in re.findall(r'\bBindTab\s*\(\s*PreparationPage\.\w+\s*,\s*"([\w-]+)"\s*\)', code):
                bound.add("prep-tab-" + suffix)
    return bound


def queries(source, controller, key):
    for m in CS.finditer(source):
        line = source.count("\n", 0, m.start()) + 1
        if m["name"] is not None:
            if not belongs_to_screen(controller, key, m["receiver"]):
                continue
            yield line, m["name"], m["type"] or "VisualElement"
        elif m["bind"] and controller == "ExpeditionConfigPanel":
            kind = {"Bind": "Button", "BindEffect": "Toggle", "BindVolume": "SliderInt"}[m["bind"]]
            yield line, m["id"], kind
            if m["bind"] == "BindVolume":
                yield line, m["id"] + "-value", "Label"


def item_sprites(root: Path, errors: list[str]):
    """カタログで使うシートだけを読み、GUID と符号付きローカル ID を対にして照合する。"""
    catalog = root / "Assets/MyAsset/Data/ExpeditionItemPresentation3D.asset"
    rows = []
    for entry in re.split(r"^    itemId: ", read(catalog), flags=re.M)[1:]:
        item = entry.splitlines()[0].strip()
        icon = re.search(r"^    icon: \{fileID: (-?\d+), guid: ([\da-f]{32}), type: 3\}", entry, re.M)
        if icon and item.isdecimal():
            rows.append((item, icon[1], icon[2]))
    if not rows:
        return []
    needed = {key for _, _, key in rows}
    sheets = {}
    for meta in (root / "Assets").rglob("*.meta"):
        image = meta.with_suffix("")
        if image.suffix.lower() not in {".png", ".jpg", ".jpeg", ".psd", ".tga", ".tif", ".tiff", ".bmp"}:
            continue
        key = guid(image)
        if key not in needed or not image.is_file():
            continue
        source = read(meta)
        sprites = {}
        if re.search(r"^  spriteMode: 1$", source, re.M):
            sprites["21300000"] = image.stem
        else:
            for block in re.split(r"^    - serializedVersion:", source, flags=re.M)[1:]:
                name = re.search(r"^      name: (.+)$", block, re.M)
                local = re.search(r"^      internalID: (-?\d+)$", block, re.M)
                if name and local:
                    sprites[local[1]] = name[1]
        sheets[key] = (str(image.relative_to(root)), sprites)
    result = []
    for item, local, key in rows:
        path, sprites = sheets.get(key, (None, {}))
        if local not in sprites:
            errors.append(f"{catalog.name}: 品目 {item} の Sprite {path or key} / fileID {local} が見つかりません")
        result.append({"itemId": int(item), "path": path, "guid": key, "fileID": int(local), "sprite": sprites.get(local)})
    return result


def check(root: Path, element: str | None = None) -> dict:
    root = root.resolve()
    ui = root / "Assets/MyAsset/UI"
    runtime = root / "Assets/MyAsset/Runtime"
    errors = []
    views, buttons = collect_views(root, ui, errors)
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
        bound = set()
        queried_buttons = set()
        for controller in controllers:
            files = sorted(p for p in (runtime / "UI").glob(controller + ".*") if p.suffix == ".cs")
            if not files:
                errors.append(f"{view}: コントローラー {controller} が見つかりません")
            code = "\n".join(button_code(read(file)) for file in files)
            bound.update(button_handlers(controller, key, code, runtime))
            for script in files:
                for line, name, kind in queries(read(script), controller, key):
                    if name == element:
                        matches.append({"address": address, "uxml": view, "name": name, "type": kind,
                                        "script": str(script.relative_to(root)), "line": line})
                    count += 1
                    if kind == "Button":
                        queried_buttons.add(name)
                    found = views[path].get(name, [])
                    if len(found) != 1 or (kind != "VisualElement" and kind not in found):
                        errors.append(f"{script.relative_to(root)}:{line}: {view} で {name} ({kind}) が"
                                      f"一意に見つかりません。候補 {found}")
        screens[-1]["buttons"] = sorted(buttons[path])
        for missing in sorted(buttons[path] - bound):
            errors.append(f"{view}: {missing} (Button) の操作を確認してください。"
                          f"取得と clicked の登録を照合できません。対象 {', '.join(controllers)}")
        for name in sorted(bound - queried_buttons):
            if views[path].get(name) != ["Button"]:
                errors.append(f"{view}: 登録先の Button {name} が一意に見つかりません。")
    return {"itemSprites": item_sprites(root, errors), "buttons": sum(len(screen["buttons"]) for screen in screens), "uxml": len(views),
            "screens": screens, "queries": count, "matches": matches, "errors": errors}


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
              f"要素照合 {result['queries']}件、ボタン {result['buttons']}件、エラー {len(result['errors'])}件")
        for row in result["matches"]:
            print(f"{row['script']}:{row['line']}  {row['name']} ({row['type']})  {row['address']}  {row['uxml']}")
        for error in result["errors"]:
            print(error)
    return int(bool(result["errors"]))


if __name__ == "__main__":
    raise SystemExit(main())
