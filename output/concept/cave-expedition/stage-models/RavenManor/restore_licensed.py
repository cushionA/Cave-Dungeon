import csv
import hashlib
import os
import shutil
import tarfile
import winreg
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

base = Path(__file__).resolve().parent
home = base / "Unity/Assets/RavenManor"
packages = {
    "Convent": "Colonial Convent Church Environment.unitypackage",
    "Dungeon": "Dungeon Dungeons.unitypackage",
    "Hospital": "Abandoned Psychiatric Hospital.unitypackage",
}


def package_cache():
    root = os.environ.get("ASSETSTORE_CACHE_PATH")
    if not root:
        try:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Unity Technologies\Unity Editor 5.x") as key:
                value, _ = winreg.QueryValueEx(key, "AssetStoreCacheRootPath_h2408304525")
                root = value.rstrip(b"\0").decode("utf-8")
        except FileNotFoundError:
            pass
    return Path(root or Path(os.environ["APPDATA"]) / "Unity") / "Asset Store-5.x"


def checksum(path):
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def restore():
    with (base / "sources.tsv").open(encoding="utf-8", newline="") as source:
        rows = list(csv.DictReader(source, delimiter="\t"))
    settings = {"Licensed.meta"}
    missing = {}
    for row in rows:
        key = row["Pack"]
        path = Path(row["LocalPath"])
        if key not in packages or path.parts != (key, path.name) or path.suffix not in {".fbx", ".tga", ".png", ".tif"}:
            raise ValueError(path)
        target = home / "Licensed" / path
        settings.update({f"Licensed/{key}.meta", f"Licensed/{path.as_posix()}.meta"})
        if not target.exists():
            missing.setdefault(key, {})[row["SourceGuid"] + "/asset"] = (target, row["SHA256"])
        elif checksum(target) != row["SHA256"]:
            raise ValueError(f"既存ファイルが制作時と異なります。上書きしません。{target}")

    with TemporaryDirectory(dir=base) as temp:
        for key, wanted in missing.items():
            package = next(package_cache().rglob(packages[key]), None)
            if not package:
                raise FileNotFoundError(packages[key])
            print(package.name, flush=True)
            with tarfile.open(package, "r:gz", bufsize=1024 * 1024) as archive:
                for item in archive:
                    name = item.name.removeprefix("./")
                    if name not in wanted or not item.isfile():
                        continue
                    target, digest = wanted.pop(name)
                    staged = Path(temp) / target.name
                    with archive.extractfile(item) as src, staged.open("wb") as dst:
                        shutil.copyfileobj(src, dst)
                    if checksum(staged) != digest:
                        raise ValueError(f"購入素材の版が異なります。{target.name}")
                    target.parent.mkdir(parents=True, exist_ok=True)
                    with staged.open("rb") as src, target.open("xb") as dst:
                        shutil.copyfileobj(src, dst)
                    if not wanted:
                        break
            if wanted:
                raise FileNotFoundError([p.name for p, _ in wanted.values()])

    with ZipFile(base / "ImportSettings.zip") as archive:
        for name in sorted(settings):
            path = home / name
            data = archive.read(name)
            if not path.exists():
                path.write_bytes(data)
            elif data.splitlines()[:2] != path.read_bytes().splitlines()[:2]:
                raise ValueError(f"Unityの参照IDが異なります。{path}")
    print(f"参照する購入素材 {len(rows)} 点を確認しました。")


if __name__ == "__main__":
    restore()
