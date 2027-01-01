"""遠征の登録を片方ずつ欠いた小さなプロジェクトで、実際の検査コマンドを試す。"""

from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


CHECKER = Path(__file__).resolve().with_name("check_expedition_scenes.py")
CATALOG = "Assets/MyAsset/Runtime/Streaming/ExpeditionSceneLoading.cs"
ADDRESSABLES = "Assets/AddressableAssetsData"
GROUP = f"{ADDRESSABLES}/AssetGroups/Stage_LongExpedition.asset"
HUB = "Assets/Scenes/LongExpedition3D.unity"
TUTORIAL = "Assets/Scenes/LongExpeditionTutorial.unity"
TRAINING_STAGE = f"  - scenePath: {TUTORIAL}\n    stageId: training\n"
FIRST = "Assets/Scenes/LongExpedition/Reach01.unity"
SECOND = "Assets/Scenes/LongExpedition/Reach02.unity"


class ExpeditionSceneTests(unittest.TestCase):
    def write(self, path, text):
        file = self.root / path
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text(text, encoding="utf-8")

    def replace(self, path, old, new):
        text = (self.root / path).read_text(encoding="utf-8")
        self.assertIn(old, text)
        self.write(path, text.replace(old, new, 1))

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.write(CATALOG, f'const string Hub = "{HUB}";\n'
                   f'string[] s_CatalogPaths = {{ Hub, "{FIRST}", "{SECOND}", }};')
        self.write(f"{ADDRESSABLES}/AddressableAssetSettings.asset",
                   f"MonoBehaviour:\n  m_GroupAssets:\n  - {{fileID: 1, guid: {'a'*32}}}\n  m_BuildSettings:\n")
        self.write(GROUP + ".meta", f"guid: {'a'*32}\n")
        self.write(f"{ADDRESSABLES}/Schema.asset.meta", f"guid: {'b'*32}\n")
        self.write(f"{ADDRESSABLES}/Schema.asset", "  m_IncludeInBuild: 1\n")
        entries = ""
        for i, scene in enumerate([HUB, FIRST, SECOND], 1):
            guid = str(i) * 32
            self.write(scene + ".meta", f"guid: {guid}\n")
            entries += f"  - m_GUID: {guid}\n    m_Address: {scene}\n"
        self.write(GROUP, f"  m_SerializeEntries:\n{entries}"
                   f"  - m_GUID: {'d'*32}\n    m_Address: material/other\n"
                   f"  m_SchemaSet:\n    m_Schemas:\n    - {{fileID: 1, guid: {'b'*32}}}\n")
        self.write(HUB, f"""  stageAssets:
  - scenePath: {FIRST}
    stageId: reach-01
  - scenePath: {SECOND}
    stageId: reach-02
  areaPaths:
  - {FIRST}
  - {SECOND}
  pointId: expedition.mock.trailhead
  destinations:
  - pointId: expedition.mock.trailhead
    areaScenePath:
  - pointId: reach-01
    areaScenePath: {FIRST}
  - pointId: reach-02
    areaScenePath: {SECOND}
  areas:
  - scenePath: {HUB}
    shape:
      areaId: mine
  - scenePath: {FIRST}
    shape:
      areaId: reach-01
  - scenePath: {SECOND}
    shape:
      areaId: reach-02
""")
        self.write(FIRST, "      propertyPath: pointId\n      value: reach-01\n")
        self.write(SECOND, "  pointId: reach-02\n")

    def snapshot(self):
        return {file: (file.stat().st_mtime_ns, file.read_bytes())
                for file in self.root.rglob("*") if file.is_file()}

    def check(self, *expected_errors):
        before = self.snapshot()
        result = subprocess.run([sys.executable, "-B", str(CHECKER)], cwd=self.root,
                                capture_output=True, text=True, check=False)
        self.assertEqual(before, self.snapshot())
        self.assertEqual(1 if expected_errors else 0, result.returncode, result.stderr)
        for message in expected_errors:
            self.assertIn(message, result.stderr)

    def test_matching_project_is_unchanged(self):
        self.check()

    def add_tutorial(self):
        self.write(TUTORIAL, "GameObject:\n  m_Name: Training\n")
        self.write(TUTORIAL + ".meta", f"guid: {'4'*32}\n")
        self.replace(CATALOG, "Hub,", f'Hub, "{TUTORIAL}",')
        self.replace(GROUP, "  m_SchemaSet:",
                     f"  - m_GUID: {'4'*32}\n    m_Address: {TUTORIAL}\n  m_SchemaSet:")
        self.replace(HUB, "  stageAssets:\n", "  stageAssets:\n" + TRAINING_STAGE)

    def test_tutorial_is_a_stage_without_a_waystone(self):
        self.add_tutorial()
        self.check()

    def test_tutorial_stage_requires_catalog_entry(self):
        self.replace(HUB, "  stageAssets:\n", "  stageAssets:\n" + TRAINING_STAGE)
        self.check(HUB, "stageAssets", TUTORIAL, "training")

    def test_tutorial_requires_exactly_one_matching_stage(self):
        self.add_tutorial()
        original = (self.root / HUB).read_text(encoding="utf-8")
        for row in ("", TRAINING_STAGE * 2, TRAINING_STAGE.replace("training", "tutorial"),
                    TRAINING_STAGE.replace(TUTORIAL, SECOND)):
            with self.subTest(row=row):
                self.write(HUB, original.replace(TRAINING_STAGE, row))
                self.check(HUB, "stageAssets", TUTORIAL, "training")

    def test_tutorial_is_excluded_from_autosave_travel_and_map(self):
        self.add_tutorial()
        original = (self.root / HUB).read_text(encoding="utf-8")
        for table, row in (
                ("areaPaths", f"  - {TUTORIAL}\n"),
                ("destinations", f"  - pointId: training\n    areaScenePath: {TUTORIAL}\n"),
                ("areas", f"  - scenePath: {TUTORIAL}\n    shape:\n      areaId: training\n")):
            with self.subTest(table=table):
                self.write(HUB, original.replace(f"  {table}:\n", f"  {table}:\n{row}"))
                self.check(HUB, table, TUTORIAL)

    def test_missing_only_from_runtime(self):
        self.replace(CATALOG, f'"{SECOND}",', "")
        self.check(SECOND, "s_CatalogPaths")

    def test_missing_only_from_addressables(self):
        self.replace(GROUP, f"  - m_GUID: {'2'*32}\n    m_Address: {FIRST}\n", "")
        self.check(FIRST, "address")

    def test_duplicate_catalog_scene_ignores_case(self):
        self.replace(CATALOG, "Hub,", f'Hub, "{HUB.replace("Long", "long")}",')
        self.check("Duplicate", HUB)

    def test_comment_does_not_count_as_registration(self):
        self.replace(CATALOG, f'"{SECOND}",', f'/* "{SECOND}", */')
        self.check(SECOND, "s_CatalogPaths")

    def test_address_disabled_in_schema(self):
        self.replace(f"{ADDRESSABLES}/Schema.asset", "  m_IncludeInBuild: 1",
                     "  m_IncludeInBuild: 1\n  m_IncludeAddressInCatalog: 0")
        self.check(FIRST, "address")

    def test_duplicate_address(self):
        self.replace(GROUP, "  m_SchemaSet:", f"  - m_GUID: {'2'*32}\n    m_Address: {FIRST}\n  m_SchemaSet:")
        self.check(FIRST, "found 2")

    def test_address_points_to_another_scene(self):
        self.replace(GROUP, "2"*32, "3"*32)
        self.check(FIRST, SECOND)

    def test_invalid_guid(self):
        self.replace(GROUP, "3"*32, "not-a-guid")
        self.check(SECOND, "GUID", GROUP)

    def test_missing_scene_and_meta_each_fail(self):
        for path in (SECOND, SECOND + ".meta"):
            with self.subTest(path=path):
                file = self.root / path
                original = file.read_bytes()
                file.unlink()
                self.check(SECOND)
                file.write_bytes(original)

    def test_duplicate_scene_meta_guid(self):
        self.replace(SECOND + ".meta", "3"*32, "2"*32)
        self.check(FIRST, SECOND, "GUID")

    def test_added_scene_not_registered_on_either_side(self):
        extra = FIRST.replace("01", "03")
        self.write(extra, "  pointId: reach-03\n")
        self.write(extra + ".meta", f"guid: {'4'*32}\n")
        self.check(extra)

    def test_mismatched_and_duplicate_ids(self):
        for field in ("areaId", "pointId", "stageId"):
            with self.subTest(field=field):
                original = (self.root / HUB).read_bytes()
                self.replace(HUB, f"{field}: reach-02", f"{field}: reach-01")
                self.check(HUB, field, SECOND, "reach-01", "reach-02")
                (self.root / HUB).write_bytes(original)

    def test_missing_autosave_area(self):
        self.replace(HUB, f"  - {FIRST}\n", "")
        self.check(HUB, "areaPaths", FIRST)

    def test_wrong_camp_point(self):
        self.replace(HUB, "  pointId: expedition.mock.trailhead", "  pointId: reach-01")
        self.check(HUB, "pointId", "reach-01", "expedition.mock.trailhead")

    def test_wrong_waystone_in_scene(self):
        self.replace(FIRST, "reach-01", "reach-02")
        self.check(FIRST, "pointId", "reach-01", "reach-02")

    def test_world_catalog_asset_registers_scene_without_editing_csharp(self):
        script_guid = "7f4c9a2e1b8d40e593a6c1d7e8f02b41"
        self.write("Assets/MyAsset/Core/Map/ExpeditionWorldCatalog.cs.meta", f"guid: {script_guid}\n")
        extra_scene = "Assets/Scenes/Production/Crypt01.unity"
        title_scene = "Assets/Scenes/Production/Title.unity"
        for idx, scene in enumerate((extra_scene, title_scene), 8):
            guid = str(idx) * 32
            self.write(scene, "GameObject:\n  m_Name: Scene\n")
            self.write(scene + ".meta", f"guid: {guid}\n")
            self.replace(GROUP, "  m_SchemaSet:",
                         f"  - m_GUID: {guid}\n    m_Address: {scene}\n  m_SchemaSet:")
        # Windows 改行 (CRLF) のアセットと additionalScenePaths の両方を検証する。
        asset = self.root / "Assets/MyAsset/Data/ProductionWorldCatalog.asset"
        asset.parent.mkdir(parents=True, exist_ok=True)
        asset.write_bytes((
            "%YAML 1.1\r\n"
            "MonoBehaviour:\r\n"
            f"  m_Script: {{fileID: 11500000, guid: {script_guid}, type: 3}}\r\n"
            "  stages:\r\n"
            f"  - scenePath: {extra_scene}\r\n"
            "    stageId: crypt-01\r\n"
            "  additionalScenePaths:\r\n"
            f"  - {title_scene}\r\n"
        ).encode("utf-8"))
        self.check()

        # 不正なシーンパスは黙殺せずエラーで弾く。
        asset.write_text(
            "%YAML 1.1\nMonoBehaviour:\n"
            f"  m_Script: {{fileID: 11500000, guid: {script_guid}, type: 3}}\n"
            "  stages:\n  - scenePath: BadPathWithoutUnity\n",
            encoding="utf-8",
        )
        self.check("Invalid expedition scene path", "BadPathWithoutUnity")

