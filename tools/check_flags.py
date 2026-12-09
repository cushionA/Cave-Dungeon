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
FIELD_SCOPES = {"completionFlag": "global", "requiredGlobalFlag": "global", "requiredClearFlag": None}
# UnityEvent から呼ぶ ExpeditionFlagState3D のメソッド
EVENT_SCOPES = {"MarkGlobalFlag": "global", "MarkLocalFlag": "local"}

KEY_LINE = re.compile(r"^(?P<indent>\s*(?:- )?)(?P<key>\w+):(?: (?P<value>.*))?$")
FLAG_FIELDS = ("flagId", *FIELD_SCOPES)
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


def scan_asset(text: str) -> list[tuple[int, str, str | None]]:
    """シリアライズされたアセットから（行番号, フラグ ID, 範囲）を集める. 空の値は除く."""
    found: list[tuple[int, str, str | None]] = []
    previous: tuple[int, str, str] | None = None  # 直前の行の（キーの列, キー, 値）
    pending_event: str | None = None
    pending_override: str | None = None
    for number, line in enumerate(text.splitlines(), 1):
        match = KEY_LINE.match(line)
        if not match:
            previous = None
            continue
        column, key, value = len(match["indent"]), match["key"], yaml_value(match["value"])
        flag: tuple[str, str | None] | None = None
        if key == "flagId":
            scope = None
            if previous and previous[0] == column and previous[1] == "scope":
                scope = CONDITION_SCOPES.get(previous[2])
            flag = (value, scope)
        elif key in FIELD_SCOPES:
            flag = (value, FIELD_SCOPES[key])
        elif key == "m_Target":
            pending_event = None
        elif key == "m_MethodName":
            pending_event = EVENT_SCOPES.get(value)
        elif key == "m_StringArgument" and pending_event:
            flag = (value, pending_event)
            pending_event = None
        elif key == "propertyPath":
            override = OVERRIDE_PATH.search(value)
            pending_override = override["field"] if override else None
        elif key == "value" and pending_override:
            flag = (value, FIELD_SCOPES.get(pending_override))
            pending_override = None
        if flag and flag[0]:
            found.append((number, flag[0], flag[1]))
        previous = (column, key, value)
    return found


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
        text = path.read_text(encoding="utf-8", errors="replace")
        if not text.startswith("%YAML"):
            continue
        rel = path.relative_to(root).as_posix()
        uses.extend(Use(rel, line, flag_id, scope) for line, flag_id, scope in scan_asset(text))
    return uses


def check(root: Path, data: dict) -> list[str]:
    flags = {entry["id"]: entry for entry in data["flags"]}
    families = data["families"]
    problems: list[str] = []
    used: set[str] = set()
    for use in collect_uses(root, data["scanRoots"]):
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
