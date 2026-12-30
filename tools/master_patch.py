"""管理表の数値変更を元の ScriptableObject の対応する行に限定する。"""

import csv
from dataclasses import replace
import math
import os
from pathlib import Path
import re
import shutil
import struct
import tempfile

from check_build_placeholders import GUID


ACTION = ("mpCost", "staminaCost", "staminaPerSecond")
EDITABLE = {
    "ActionDefinition": ACTION,
    "AttackInfo": ACTION + (
        "damageMultiplier", "guardDamage", "armorBreakValue", "inputWindow", "healAmount",
        "multiLockRange", "aiEvaluation.effectiveRangeMax", "projectileInfo.speed",
        "projectileInfo.lifetime", "projectileInfo.homingStrength", "attack3D.radius",
        "attack3D.projectileRadius"),
    "CharacterInfo": ("maxHp", "maxMp", "maxStamina", "staminaRecoveryRate",
                      "staminaRecoveryDelay", "targetingLimit", "moveSpeed"),
    "ExpeditionSquadRules": ("maxCount", "maxCost"),
}
INTEGERS = {"mpCost", "healAmount", "maxHp", "maxMp", "targetingLimit", "maxCount", "maxCost"}


def check_number(field, value, values):
    error = ValueError(f"{field} の数値が範囲外です。{value!r}")
    if field in INTEGERS:
        lower = 1 if field == "maxHp" else 0
        if not re.fullmatch(r"0|[1-9][0-9]*", value) or not lower <= int(value) <= 2147483647:
            raise error
        return
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[Ee][+-]?[0-9]+)?", value):
        raise error
    try:
        number, = struct.unpack("f", struct.pack("f", float(value)))
    except OverflowError:
        raise error from None
    if not math.isfinite(number) or (number == 0 and re.search("[1-9]", value.lower().split("e")[0])):
        raise error
    shape = values.get("attack3D.shape")
    if number == 0 and (field in ("damageMultiplier", "attack3D.halfExtents")
                        or (field == "attack3D.radius" and shape == "2")
                        or (field in ("projectileInfo.speed", "projectileInfo.lifetime",
                                      "attack3D.projectileRadius") and shape == "3")):
        raise error
    if field in ("attackRange", "cooldown", "sightRange") and number < 0.1:
        raise error


def csv_row(row):
    # 素材名などを表計算で数式として評価させない。符号付きの fileID はそのまま扱う。
    return {k: "'" + v if isinstance(v, str) and v.lstrip().startswith(("=", "+", "-", "@"))
            and not re.fullmatch("-[0-9]+", v) else v for k, v in row.items()}


def plan(assets, path, validate):
    changes = []
    pending = {}
    seen = set()
    with path.open(encoding="utf-8-sig", newline="") as source:
        reader = csv.DictReader(source, strict=True)
        columns = reader.fieldnames or []
        required = {"type", "path", "guid", "fileID", "sha256"}
        allowed = {field for a in assets.values() for field in a.row()}
        if len(columns) != len(set(columns)) or not required <= set(columns) <= allowed:
            raise ValueError("列が不足、重複、または未対応です。list --format csv の列を使ってください。")
        for row in reader:
            location = f"{path}:{reader.line_num}"
            if None in row or None in row.values():
                raise ValueError(f"{location} 列数が合いません。")
            key = row["guid"], row["fileID"]
            if key in seen or key not in assets:
                raise ValueError(f"{location} 行が重複しているか、該当するマスタがありません。{key}")
            seen.add(key)
            asset = assets[key]
            before = csv_row(asset.row())
            values = asset.values.copy()
            for field, value in row.items():
                if value == before.get(field, ""):
                    continue
                if field not in EDITABLE.get(asset.kind, ()) or field not in before:
                    raise ValueError(f"{location} {field} は変更できません。再出力してから編集してください。")
                check_number(field, value, values)
                values[field] = value
                if asset.path not in pending:
                    pending[asset.path] = asset.data, asset.data.splitlines(keepends=True)
                lines = pending[asset.path][1]
                index = asset.lines[field]
                name = field.split(".")[-1]
                line = lines[index].decode("utf-8")
                match = re.fullmatch(rf"( +{name}: +){re.escape(before[field])}([ \r\n]*)", line)
                if not match:
                    raise ValueError(f"{asset.path}:{index+1} 元の数値を確認できません。")
                lines[index] = (match[1] + value + match[2]).encode("utf-8")
                changes.append({"path": row["path"], "field": field, "line": index + 1,
                                "before": before[field], "after": value})
            if values != asset.values:
                validate(replace(asset, values=values), assets)
        if not seen:
            raise ValueError("変更表に行がありません。")
    return changes, {path: (raw, b"".join(lines)) for path, (raw, lines) in pending.items()}


def swap(path, expected, replacement, guid=None):
    # 同じディレクトリで置き換え、途中まで書いたファイルをインポート対象にしない。
    with tempfile.NamedTemporaryFile(dir=path.parent, prefix=".master-", delete=False) as stream:
        temp = Path(stream.name)
        try:
            stream.write(replacement)
            stream.close()
            shutil.copymode(path, temp)
            if guid:
                meta = GUID.search(Path(str(path) + ".meta").read_bytes())
                if not meta or meta[1].decode().lower() != guid:
                    raise ValueError(f"{path} の GUID が変わりました。")
            if path.resolve() != Path.cwd() / path or path.read_bytes() != expected:
                raise ValueError(f"{path} が変更されたかリンク先です。置き換えを中止しました。")
            os.replace(temp, path)
        finally:
            temp.unlink(missing_ok=True)


def patch_csv(assets, path, apply, validate):
    changes, pending = plan(assets, path, validate)
    if apply and pending:
        if Path("Temp/UnityLockfile").exists():
            raise ValueError("Temp/UnityLockfile があります。Unity を閉じてから適用してください。")
        expected = {a.path: a.guid for a in assets.values()}
        written = []
        try:
            for target, (old, new) in pending.items():
                swap(target, old, new, expected[target])
                written.append(target)
        except (OSError, ValueError) as exc:
            conflicts = []
            for target in reversed(written):
                old, new = pending[target]
                try:
                    swap(target, new, old)
                except (OSError, ValueError):
                    conflicts.append(str(target))
            if conflicts:
                raise ValueError(f"{exc} 復元できないファイルがあります。{conflicts}") from exc
            raise
    return {"applied": apply, "files": len(pending), "changes": changes}
