"""検証した My Assets または非公開 tar から Pixel Crushers だけを空の作業場所に復元する。"""
from __future__ import annotations

import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import tarfile


_PC = "Assets/Plugins/Pixel Crushers"
_ED = "Assets/Editor Default Resources"
_DIALOGUE = _ED + "/Dialogue System"
_QUEST = _ED + "/Quest Machine"
# Plugins と Pixel Crushers の .meta は Git 管理。共有の Editor Default Resources は丸ごと置換しない。
ROOTS = (_PC, _ED + ".meta", _DIALOGUE, _DIALOGUE + ".meta", _QUEST, _QUEST + ".meta")
_GENERATED = {_PC + "/Common/checked.txt", _PC + "/Common/checked.txt.meta"}
_RETIRED = tuple(_PC + "/" + name for name in (
    "Quest Machine/Demo",
    "LoveHate/Example",
    "Dialogue System/Third Party Support/TK2D Support.unitypackage",
    "Quest Machine/Prefabs/Quest Machine.prefab",
    "Quest Machine/Prefabs/UI/Quest Alert UI.prefab",
    "Quest Machine/Prefabs/UI/Quest Dialogue UI.prefab",
    "Quest Machine/Prefabs/UI/Quest HUD.prefab",
    "Quest Machine/Prefabs/UI/Quest Journal UI.prefab",
))

# 共有素材と Editor Default Resources.meta は先頭の Dialogue System 版を採用する。
PACKAGES = {
    "Dialogue System for Unity.unitypackage": "f1a40969fa34e5e6951b81629911fcb2facd69841f628743a7eaf14570c7f1f7",
    "Quest Machine.unitypackage": "9ae904f73459349b7d6a8b96eb1c279831b1407ad0c6240d309bd37fca130003",
    "LoveHate.unitypackage": "e14afb8637878d0202a606024c9c87078c6445dfd2aae37eeb585500b2e370b2",
}
ARCHIVE_SHA256 = "14ca37f11315db05b011e9baacded2368aed88145035ccd1ff54d6dde17ff813"
_STAGED = "1abb6af34da22445593b860eb495a374f8d465ace29dee0c3da8f0dd90d31202"
# Unity 6000.7.0f1 の初回インポートで一部の画像 .meta が更新される。
CURRENT = {_STAGED, "a12a40e8a2bbb2e9947989d1d219cda4f1a68471fede0568b3c8b7053c9fce8a"}
LEGACY = {
    "5ed66f01aca484f06b9ad6ed4183f1d1b6a02825caf08a906ff6b89a4fa4c909",
    "650910c76771ca6161737e940210f39cb65c08e58e6e47575bea7e16edc6e8a7",
    "5173e8527008041e45485e9b2118b655b3b79710639c724dfe796f437ff1cae2",
    "26deaed528030fc3fca93386b20d8fc4cd986e4893a4646ac67624c3bc335c94",
}


def _digest(files: dict[str, str]) -> str:
    listing = "".join(f"{files[name]}  {name}\n" for name in sorted(files))
    return hashlib.sha256(listing.encode("utf-8")).hexdigest()


def tree_hash(project: Path) -> str:
    """既存の編集や未知のファイルも含めて照合する。日時を含む確認ファイルの組だけを除く。"""
    files = {}

    def visit(path: Path) -> None:
        if path.is_symlink():
            raise ValueError("管理対象にシンボリックリンクがあります。")
        if path.is_dir():
            for child in path.iterdir():
                visit(child)
        elif path.is_file():
            key = path.relative_to(project).as_posix()
            if key not in _GENERATED:
                files[key] = hashlib.sha256(path.read_bytes()).hexdigest()
        else:
            raise ValueError("管理対象に特殊ファイルがあります。")

    try:
        for name in ROOTS:
            root = project / name
            if any(p.is_symlink() for p in (project, project / "Assets", root.parent)):
                raise ValueError("管理対象にシンボリックリンクがあります。")
            if root.exists() or root.is_symlink():
                visit(root)
    except OSError as error:
        raise ValueError("既存の管理対象を読み取れません。") from error
    return _digest(files)


def _verified(path: Path, expected: str) -> bytes:
    # 検査したバイト列そのものを解凍する。
    if path.is_symlink() or not path.is_file():
        raise ValueError(f"通常ファイルを指定してください。{path.name}")
    try:
        data = path.read_bytes()
    except OSError as error:
        raise ValueError(f"読み取れません。{path.name}") from error
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"検証済みの SHA-256 と一致しません。{path.name}")
    return data


def _members(data: bytes):
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as tar:
        for entry in tar:
            if entry.isdir():
                continue
            if not entry.isfile():
                raise ValueError("アーカイブにリンクまたは特殊ファイルがあります。")
            yield entry.name, tar.extractfile(entry)


def _managed(path: str) -> bool:
    if not path.startswith("Assets/") or ".." in path.split("/") or "\\" in path or str(PurePosixPath(path)) != path:
        raise ValueError("不正なアセットパスです。")
    if path in _GENERATED:
        return False
    if path.startswith(_PC + "/"):
        return not any(path in (base, base + ".meta") or path.startswith(base + "/") for base in _RETIRED)
    if path in ROOTS[1:]:
        return True
    asset = PurePosixPath(path.removesuffix(".meta"))
    return asset.suffix in {_DIALOGUE: (".png", ".uss"), _QUEST: (".png",)}.get(str(asset.parent), ())


def _package(data: bytes, files: dict[str, bytes]) -> None:
    # unitypackage の gzip 拡張ヘッダーに配布時の版と出所が入る。
    length = int.from_bytes(data[14:16], "little")
    origin = json.loads(data[16:16 + length])
    assets = {}
    for name, payload in _members(data):
        key, _, part = name.rpartition("/")
        if part in ("pathname", "asset.meta", "asset"):
            assets.setdefault(key, {})[part] = payload.read()
    for item in assets.values():
        path = item["pathname"].decode("utf-8-sig").splitlines()[0].strip()
        if (path != _ED and not _managed(path)) or path + ".meta" in files:
            continue
        meta = item["asset.meta"]
        if "asset" in item:
            files[path] = item["asset"]
            # 配布元の値はダウンロード時のヘッダーに合わせ、フォルダーの .meta は変更しない。
            meta = meta.split(b"\nAssetOrigin:")[0].rstrip(b"\n") + f"""
AssetOrigin:
  serializedVersion: 1
  productId: {origin['id']}
  packageName: {origin['title']}
  packageVersion: {origin['version']}
  assetPath: {json.dumps(path, ensure_ascii=False)}
  uploadId: {origin['upload_id']}
""".encode("utf-8")
        files[path + ".meta"] = meta


def _stage(dest: Path, files: dict[str, bytes]) -> None:
    # 3製品の統合結果も照合してから、空のステージにだけ書き込む。
    if _digest({key: hashlib.sha256(value).hexdigest() for key, value in files.items()}) != _STAGED:
        raise ValueError("復元結果が検証済みの構成と一致しません。")
    if dest.is_symlink() or (dest.exists() and (not dest.is_dir() or any(dest.iterdir()))):
        raise ValueError("復元先には空のディレクトリを指定してください。")
    dest.mkdir(parents=True, exist_ok=True, mode=0o700)
    for name, data in files.items():
        path = dest / name
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("xb") as output:
            output.write(data)


def stage_packages(cache: Path, dest: Path) -> None:
    """ローカルの My Assets から固定した3製品を復元する。"""
    files = {}
    for name, digest in PACKAGES.items():
        matches = list(cache.rglob(name))
        if len(matches) != 1:
            raise ValueError(f"キャッシュ内に対象ファイルがちょうど1つ必要です。{name}")
        _package(_verified(matches[0], digest), files)
    _stage(dest, files)


def stage_archive(archive: Path, dest: Path) -> None:
    """検証済みの非公開アーカイブから同じ構成を復元する。"""
    files = {name: data.read() for name, data in _members(_verified(archive, ARCHIVE_SHA256)) if _managed(name)}
    _stage(dest, files)
