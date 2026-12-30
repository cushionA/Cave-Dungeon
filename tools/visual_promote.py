"""Unity で組み立てて再検査した召喚用外見だけを、同じアドレスに配置する。"""
import json
from pathlib import Path
import re

from asset_impact import fingerprint
from check_build_placeholders import GUID


def _guid(file):
    match = GUID.search(Path(str(file) + ".meta").read_bytes())
    if not match:
        raise ValueError(f"GUID がありません。{file}")
    return match[1].decode().lower()


def _project_file(root, path):
    if not path.startswith("Assets/") or "\\" in path or ":" in path or any(
            part in ("", ".", "..") for part in path.split("/")):
        raise ValueError(f"Assets 内のファイルを指定してください。{path}")
    full = root / path
    if full.resolve() != full or not full.is_file() or Path(str(full) + ".meta").is_symlink():
        raise ValueError(f"ファイルの消失またはリンクを検出しました。{path}")
    return full


def check_references(root, guid, references):
    # 再生成すると内部の local ID は変わる。GUID のみで外見を取得する欄に限る。
    for ref in references:
        source = _project_file(root, ref["file"])
        index = ref["line"] - 1
        lines = source.read_text(encoding="utf-8-sig").splitlines()
        expected = ["visualPrefabReference:", "m_AssetGUID: " + guid, "m_SubObjectName:",
                    "m_SubObjectType:", "m_SubObjectGUID:"]
        if (ref["localId"] is not None or source.suffix not in (".unity", ".prefab") or index < 1
                or [s.strip() for s in lines[index-1:index+4]] != expected):
            raise ValueError(f"{ref['file']}:{ref['line']} に外見以外の参照があります。個別に確認してください。")


def replacement(root, old, candidate, destination, references):
    if not references or candidate.name != destination.name or candidate.suffix != ".prefab":
        raise ValueError(f"配置先を確認し、cave create_visual で別のフォルダーに {destination.name} を作成してください。")
    before = _project_file(root, old.as_posix())
    model = _project_file(root, candidate.as_posix())
    check_references(root, _guid(before), references)

    receipt = root / "Library/CaveVisuals" / (_guid(model) + ".json")
    if not receipt.is_file() or receipt.resolve() != receipt:
        raise ValueError("Unity の検査記録がありません。cave create_visual で候補を作成してください。")
    data = json.loads(receipt.read_bytes())
    if (not isinstance(data, dict) or data.get("template") != old.as_posix() or data.get("path") != candidate.as_posix()
            or not isinstance(data.get("files"), dict)
            or not {old.as_posix(), candidate.as_posix()} <= data["files"].keys()):
        raise ValueError("候補と元の Prefab が検査記録と一致しません。")
    content = model.read_bytes()
    for path, saved in data["files"].items():
        file = _project_file(root, path)
        if not Path(str(file) + ".meta").is_file() or fingerprint(file) != saved:
            raise ValueError(f"組み立て後に変更されています。{path} を確認し、別名のフォルダーで再作成してください。")
    return content
