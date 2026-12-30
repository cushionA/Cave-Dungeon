"""遠征のシーン一覧、ビルド対象の Addressables と暁鐘の区画登録を読み取り専用で照合する。"""

from collections import Counter
from pathlib import Path
import re
import sys

from check_build_placeholders import GUID, included_catalog_entries, validate_expedition_catalog


HUB = Path("Assets/Scenes/LongExpedition3D.unity")
TUTORIAL = HUB.with_name("LongExpeditionTutorial.unity").as_posix()
REACHES = HUB.parent / "LongExpedition"
CAMP_POINT = "expedition.mock.trailhead"


def scene_catalog():
    # PR の検査では、Unity が生成する Library や素材用のパッケージを必要としない。
    assets = {}
    for files in (Path("Assets/AddressableAssetsData").rglob("*.asset.meta"),
                  Path("Assets").rglob("*.unity.meta")):
        for meta in files:
            match = GUID.search(meta.read_bytes())
            if not match:
                raise ValueError(f"{meta} に GUID がありません。")
            guid = match[1].lower()
            if guid in assets:
                raise ValueError(f"GUID {guid.decode()} が重複しています。{assets[guid]}.meta / {meta}")
            assets[guid] = meta.with_suffix("")
    entries = included_catalog_entries(assets, scenes_only=True)
    return validate_expedition_catalog(entries)


def rows(text, name):
    """Unity のコンポーネント直下のリストを、入れ子の属性を含む行単位で返す。"""
    for block in re.findall(rf"^  {name}: *\n((?:(?:  - |    ).*(?:\n|$))*)", text, re.MULTILINE):
        yield from re.split(r"^  - ", block, flags=re.MULTILINE)[1:]


def field(row, name):
    match = re.search(rf"^ *{name}: *(.*)$", row, re.MULTILINE)
    return match[1].strip().strip("\"'") if match else ""


def compare(name, actual, expected):
    actual = Counter(actual)
    expected = Counter(expected)
    if actual != expected:
        raise ValueError(f"{HUB} の {name} が不一致です。"
                         f" 不足 {list((expected - actual).elements())}、"
                         f"余分または重複 {list((actual - expected).elements())}")


def check_point(scene, text, expected):
    # Waystone プレハブの上書きとシーンに直接置いた地点の両方を読む。
    ids = re.findall(r"^(?: +propertyPath: pointId\n +value|  pointId): *(.*)$", text, re.MULTILINE)
    if [value.strip().strip("\"'") for value in ids] != [expected]:
        raise ValueError(f"{scene} の pointId は {expected} が必要です。検出 {ids}")


def validate_reaches(catalog):
    hub = HUB.as_posix()
    if hub not in catalog:
        raise ValueError(f"{hub} が s_CatalogPaths にありません。")
    scenes = sorted(REACHES.glob("Reach*.unity"))
    if not scenes:
        raise ValueError(f"{REACHES} に区画シーンがありません。")
    reaches = {}
    for scene in scenes:
        match = re.fullmatch(r"Reach([0-9]+)\.unity", scene.name)
        index = int(match[1]) if match else 0
        if index < 1 or scene.name != f"Reach{index:02}.unity":
            raise ValueError(f"{scene} の区画番号が不正です。")
        if scene.as_posix() not in catalog:
            raise ValueError(f"{scene} が s_CatalogPaths にありません。")
        expected = f"reach-{index:02}"
        reaches[scene.as_posix()] = expected
        check_point(scene, scene.read_text(encoding="utf-8-sig"), expected)
    for index in range(1, len(reaches) + 1):
        path = REACHES / f"Reach{index:02}.unity"
        if path.as_posix() not in reaches:
            raise ValueError(f"区画が連続していません。{path} がありません。")

    text = HUB.read_text(encoding="utf-8-sig")
    check_point(HUB, text, CAMP_POINT)
    compare("areaPaths", (row.strip().strip("\"'") for row in rows(text, "areaPaths")), reaches.keys())
    # 訓練場は野営地からロードするが、自動保存・転移・地図の対象には含めない。
    training = {TUTORIAL: "training"} if TUTORIAL in catalog else {}
    for table, path_key, id_key, extra in (
            ("stageAssets", "scenePath", "stageId", training),
            ("destinations", "areaScenePath", "pointId", {"": CAMP_POINT}),
            ("areas", "scenePath", "areaId", {hub: "mine"})):
        pairs = ((field(row, path_key), field(row, id_key)) for row in rows(text, table))
        compare(f"{table}.{id_key}", pairs, (reaches | extra).items())
    return len(reaches)


def main():
    try:
        catalog = scene_catalog()
        count = validate_reaches(catalog)
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 1
    print(f"遠征のシーン {len(catalog)} 件と暁鐘の {count} 区画の登録が一致しています。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
