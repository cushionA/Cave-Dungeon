"""フラグ ID の一覧（designs/flags.json）と、シーン・Prefab・アセットに書いたフラグ ID を照合する.

終了コード: 0 = 問題なし / 1 = 未登録・範囲の食い違い・使われていない登録がある / 2 = 一覧ファイルが壊れている
"""

from __future__ import annotations

import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
REGISTRY = Path("designs/flags.json")
ASSET_SUFFIXES = (".unity", ".prefab", ".asset")
SCOPES = ("global", "local")

# FlagConditionScope の値（Global = 0、MapLocal = 1）
CONDITION_SCOPES = {"0": "global", "1": "local"}
# フラグ ID を持つフィールドと、そのフラグの範囲（None は範囲を決めない）
FIELD_SCOPES = {"completionFlag": "global", "requiredGlobalFlag": "global", "requiredClearFlag": None,
                "victoryFlag": "local"}
GLOBAL_ARRAYS = ("milestoneFlags", "carryGlobalFlags")
# UnityEvent から呼ぶ ExpeditionFlagState3D のメソッド
EVENT_SCOPES = {"MarkGlobalFlag": "global", "MarkLocalFlag": "local"}

KEY_LINE = re.compile(r"^(?P<indent>\s*(?:- )?)(?P<key>\w+):(?: (?P<value>.*))?$")
FLAG_FIELDS = ("flagId", *FIELD_SCOPES)
OVERRIDE_ARRAY = re.compile(r"(?:^|\.)(?P<field>" + "|".join(GLOBAL_ARRAYS) + r")\.Array\.data\[\d+\]$")
OVERRIDE_PATH = re.compile(r"(?:^|\.)(?P<field>" + "|".join(FLAG_FIELDS) + r")$")


@dataclass(frozen=True)
class Use:
    path: str
    line: int
    flag_id: str
    scope: str | None


def yaml_value(raw: str | None) -> str:
    value = (raw or "").strip()
    if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
        value = value[1:-1]
    return value.strip()


@dataclass
class Call:
    event: str = ""
    method: str = ""
    line: int = 0
    argument: str = ""
    argument_line: int = 0
    target: str = ""
    enabled: bool = True


OVERRIDE_CALL = re.compile(
    r"(.+?)\.m_PersistentCalls\.m_Calls\.Array\.data\[(\d+)]\.(?:m_Arguments\.)?"
    r"(m_MethodName|m_StringArgument|m_Target|m_CallState)$"
)


def scan(text: str) -> tuple[list[tuple[int, str, str | None, str]], list[Call]]:
    """フラグの使用行・ID・範囲・欄名と、直接配置および Prefab で指定した UnityEvent を読む。"""
    found = []
    calls = []
    previous = None
    pending = None
    target = ""
    field = ""
    overrides = {}
    direct = None
    lines = text.splitlines()
    for number, line in enumerate(lines, 1):
        if line.startswith("--- "):
            # 同じ Prefab の別インスタンスが同じ宛先・配列番号を使っても混ぜない。
            overrides.clear()
            direct = previous = pending = None
            target = field = ""
            continue
        match = KEY_LINE.match(line)
        if not match:
            previous = None
            continue
        column, key = len(match["indent"]), match["key"]
        if key in GLOBAL_ARRAYS:
            index = number
            while index < len(lines) and lines[index].startswith(" " * column + "- "):
                value = yaml_value(lines[index][column + 2:])
                if value:
                    found.append((index + 1, value, "global", key))
                index += 1
        elif key == "m_PersistentCalls":
            field = lines[number - 2].strip().rstrip(":") if number > 1 else ""
        elif key == "m_Target":
            direct = Call(event=field, target=yaml_value(match["value"]))
            calls.append(direct)
        elif direct and key == "m_MethodName":
            direct.method, direct.line = yaml_value(match["value"]), number
        elif direct and key == "m_StringArgument":
            direct.argument, direct.argument_line = yaml_value(match["value"]), number
        elif direct and key == "m_CallState":
            direct.enabled = yaml_value(match["value"]) != "0"
            direct = None
        elif key == "target":
            target = yaml_value(match["value"])
        elif key == "propertyPath":
            pending = yaml_value(match["value"])
        elif key == "value" and pending:
            prop = OVERRIDE_PATH.search(pending)
            array = OVERRIDE_ARRAY.search(pending)
            listener = OVERRIDE_CALL.fullmatch(pending)
            value = yaml_value(match["value"])
            if prop and value:
                found.append((number, value, FIELD_SCOPES.get(prop["field"]), prop["field"]))
            if array and value:
                found.append((number, value, "global", array["field"]))
            if listener and target:
                event, index, name = listener.groups()
                identity = (target, event, index)
                if identity not in overrides:
                    overrides[identity] = Call(event=event)
                    calls.append(overrides[identity])
                call = overrides[identity]
                if name == "m_MethodName":
                    call.method, call.line = value, number
                elif name == "m_StringArgument":
                    call.argument, call.argument_line = value, number
                elif name == "m_CallState":
                    call.enabled = value != "0"
                elif number < len(lines) and lines[number].lstrip().startswith("objectReference:"):
                    call.target = lines[number].partition(":")[2].strip()
            pending = None
        elif key in FLAG_FIELDS:
            value = yaml_value(match["value"])
            scope = FIELD_SCOPES.get(key)
            if key == "flagId" and previous and previous[:2] == (column, "scope"):
                scope = CONDITION_SCOPES.get(previous[2])
            if value:
                found.append((number, value, scope, key))
        previous = (column, key, yaml_value(match["value"])) if key == "scope" else None
    for call in calls:
        if call.method in EVENT_SCOPES and call.argument:
            found.append((call.argument_line, call.argument, EVENT_SCOPES[call.method], call.method))
    return sorted(found), sorted((c for c in calls if c.method), key=lambda c: c.line)


def scan_asset(text: str) -> list[tuple[int, str, str | None]]:
    """シリアライズされたアセットから（行番号, フラグ ID, 範囲）を集める。"""
    return [(number, flag_id, scope) for number, flag_id, scope, field in scan(text)[0]]


def registry_errors(data: object, root: Path) -> list[str]:
    if not isinstance(data, dict):
        return ["一覧はオブジェクトにする"]
    errors: list[str] = []
    roots = data.get("scanRoots")
    if not isinstance(roots, list) or not roots or not all(isinstance(r, str) and r for r in roots):
        errors.append("scanRoots は空でない文字列の配列にする")
    flags, families = data.get("flags"), data.get("families")
    if not isinstance(flags, list) or not isinstance(families, list):
        return errors + ["flags と families は配列にする"]
    seen: set[str] = set()
    for i, entry in enumerate(flags):
        where = f"flags[{i}]"
        if not isinstance(entry, dict) or not isinstance(entry.get("id"), str) or not entry["id"].strip():
            errors.append(f"{where}: id がない")
            continue
        if entry["id"] in seen:
            errors.append(f"{where}: id {entry['id']} が重複している")
        seen.add(entry["id"])
        errors.extend(_common_errors(where, entry))
    for i, entry in enumerate(families):
        where = f"families[{i}]"
        prefix = entry.get("prefix") if isinstance(entry, dict) else None
        if not isinstance(prefix, str) or not prefix.endswith("."):
            errors.append(f"{where}: prefix は . で終わる文字列にする")
            continue
        if prefix in seen:
            errors.append(f"{where}: prefix {prefix} が重複している")
        seen.add(prefix)
        errors.extend(_common_errors(where, entry))
        source = entry.get("source")
        if not isinstance(source, str) or not (root / source).is_file():
            errors.append(f"{where}: source のファイルがない: {source}")
        if not isinstance(entry.get("suffix"), str) or not entry["suffix"].strip():
            errors.append(f"{where}: suffix（接頭辞の後に付く値）の説明がない")
    for entry in flags:
        if isinstance(entry, dict) and isinstance(entry.get("id"), str):
            family = find_family(entry["id"], families)
            if family:
                errors.append(f"flags: {entry['id']} は接頭辞 {family['prefix']} に含まれるので登録しない")
    return errors


def _common_errors(where: str, entry: dict) -> list[str]:
    errors = []
    if entry.get("scope") not in SCOPES:
        errors.append(f"{where}: scope は global か local にする")
    if not isinstance(entry.get("description"), str) or not entry["description"].strip():
        errors.append(f"{where}: description がない")
    return errors


def find_family(flag_id: str, families: list) -> dict | None:
    for family in families:
        prefix = family.get("prefix") if isinstance(family, dict) else None
        if isinstance(prefix, str) and flag_id.startswith(prefix) and len(flag_id) > len(prefix):
            return family
    return None


def files_under(root: Path, scan_roots: list[str], suffixes: tuple[str, ...]) -> list[Path]:
    paths: list[Path] = []
    for scan_root in scan_roots:
        base = root / scan_root
        if base.is_dir():
            paths.extend(p for p in base.rglob("*") if p.suffix in suffixes and p.is_file())
    return sorted(paths)


def collect_uses(root: Path, scan_roots: list[str]) -> list[Use]:
    uses: list[Use] = []
    for path in files_under(root, scan_roots, ASSET_SUFFIXES):
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        if not text.startswith("%YAML"):
            continue
        rel = path.relative_to(root).as_posix()
        uses.extend(Use(rel, line, flag_id, scope) for line, flag_id, scope in scan_asset(text))
    return uses


def check(root: Path, data: dict, uses: list[Use] | None = None) -> list[str]:
    flags = {entry["id"]: entry for entry in data["flags"]}
    families = data["families"]
    problems: list[str] = []
    used: set[str] = set()
    if uses is None:
        uses = collect_uses(root, data["scanRoots"])
    for use in uses:
        entry = flags.get(use.flag_id) or find_family(use.flag_id, families)
        where = f"{use.path}:{use.line}"
        if entry is None:
            problems.append(f"{where}: 未登録のフラグ ID {use.flag_id}（{REGISTRY} に登録するか、書き損じを直す）")
            continue
        used.add(entry.get("id") or entry["prefix"])
        if use.scope and use.scope != entry["scope"]:
            problems.append(
                f"{where}: {use.flag_id} を {use.scope} として使っているが、一覧では {entry['scope']}"
            )
    code = "\n".join(
        p.read_text(encoding="utf-8", errors="replace") for p in files_under(root, data["scanRoots"], (".cs",))
    )
    for flag_id in flags:
        if flag_id not in used and f'"{flag_id}"' not in code:
            problems.append(f"{REGISTRY}: {flag_id} はどこからも使われていない（不要なら一覧から消す）")
    for family in families:
        source = root / family["source"]
        if f'"{family["prefix"]}"' not in source.read_text(encoding="utf-8", errors="replace"):
            problems.append(f"{REGISTRY}: 接頭辞 {family['prefix']} が {family['source']} にない（変更に合わせて一覧を直す）")
    return problems


def load(root: Path) -> dict:
    path = root / REGISTRY
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as e:
        print(f"ERROR: {REGISTRY} を読めない: {e}", file=sys.stderr)
        sys.exit(2)
    errors = registry_errors(data, root)
    if errors:
        for error in errors:
            print(f"SCHEMA ERROR: {REGISTRY}: {error}", file=sys.stderr)
        sys.exit(2)
    return data


def main(root: Path = REPO_ROOT) -> int:
    data = load(root)
    problems = check(root, data)
    for problem in problems:
        print(problem)
    if problems:
        print(f"\n=> {len(problems)} 件。フラグ ID の書き方と一覧は .claude/skills/manage-flags/SKILL.md を参照")
        return 1
    print(f"[OK] フラグ ID {len(data['flags'])} 件、接頭辞 {len(data['families'])} 件と一致")
    return 0


if __name__ == "__main__":
    sys.exit(main())
