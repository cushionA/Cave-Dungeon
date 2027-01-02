import hashlib
import io
import json
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

import asset_impact
from asset_impact import AssetIndex, audit, report


class AssetImpactTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.clip = self.put("Assets/PLACEHOLDER_Swing.anim", "a", "clip")
        self.motion = self.put("Assets/Move.asset", "b", self.ref("a") + self.ref("a") + self.ref("c"))
        self.put("Assets/Actor.prefab", "c", self.ref("b"))
        self.put("Assets/Forest.unity", "d", self.ref("c"))
        self.put("Assets/AddressableAssetsData/AssetGroups/Battle.asset", "e",
                 "  - m_GUID: " + "a" * 32 + "\n    m_Address: motion/swing\n"
                 "    m_SerializedLabels:\n    - attack\n    - 'combat-presentation'\n"
                 "    FlaggedDuringContentUpdateRestriction: 0\n"
                 "  - m_GUID: " + "b" * 32 + "\n    m_Address: other\n    m_SerializedLabels: []\n")
        self.row = dict(id="swing", status="pending", placeholder="Assets/PLACEHOLDER_Swing.anim",
                        target=dict(file="Assets/Move.asset", object="Move", component="MotionDefinition",
                                    property="info.activeClip"))

    def put(self, name, guid, text):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text("%YAML 1.1\n" + text, encoding="utf-8")
        Path(str(path) + ".meta").write_text("guid: " + guid * 32 + "\n")
        return path

    @staticmethod
    def ref(guid):
        return "  clip: {fileID: -8041038728435681692, guid: " + guid * 32 + ", type: 2}\n"

    def index(self):
        return AssetIndex(self.root, [p.relative_to(self.root) for p in self.root.rglob("*.meta")])

    def test_multiple_uses_cycles_address_and_precise_id(self):
        info = report(self.index(), [self.row], self.row)
        self.assertEqual([2, 3], [use["line"] for use in info["references"]])
        self.assertEqual("-8041038728435681692", info["references"][0]["localId"])
        self.assertEqual(["Assets/Forest.unity"], info["scenes"])
        self.assertEqual("motion/swing", info["addresses"][0]["address"])
        self.assertEqual(["attack", "combat-presentation"], info["addresses"][0]["labels"])
        self.assertEqual(2, info["addresses"][0]["line"])
        self.assertEqual([], self.index().addresses["Assets/Move.asset"][0]["labels"])
        self.assertIn("addressable", info["warnings"])
        self.assertIn("shared", info["warnings"])

    def test_recorded_binding_has_three_distinct_failure_modes(self):
        def fingerprint(file):
            def digest(path):
                return hashlib.sha256(path.read_bytes()).digest()
            return hashlib.sha256(digest(file) + digest(Path(str(file) + ".meta"))).hexdigest()
        live = self.put("Assets/Swing.anim", "f", "clip")
        self.motion.write_text("%YAML 1.1\n" + self.ref("f"))
        self.row.update(status="placed", path="Assets/Swing.anim",
                        binding=dict(guid="f" * 32, localId=-8041038728435681692,
                                     assetHash=fingerprint(live), targetHash=fingerprint(self.motion)))
        self.assertEqual(([], []), audit(self.index(), [self.row]))
        live.write_text("edited")
        errors, warnings = audit(self.index(), [self.row])
        self.assertFalse(errors)
        self.assertIn("assetHash", str(warnings))
        self.row["binding"]["localId"] = 1
        self.assertIn("localId", str(audit(self.index(), [self.row])[0]))
        self.row["binding"]["guid"] = "0" * 32
        self.assertIn("GUID", str(audit(self.index(), [self.row])[0]))

    def test_shared_bindings_cannot_reuse_one_saved_reference_for_two_slots(self):
        live = self.put("Assets/Swing.anim", "f", "clip")
        first = self.ref("f")
        other = first.replace("-8041038728435681692", "23")
        self.motion.write_text("%YAML 1.1\n" + first + other)
        binding = dict(guid="f" * 32, localId=-8041038728435681692,
                       assetHash=asset_impact.fingerprint(live), targetHash=asset_impact.fingerprint(self.motion))
        row = dict(self.row, status="placed", path="Assets/Swing.anim", binding=binding)
        child = dict(row, id="swing-ref-1", target=dict(row["target"], property="info.recoveryClip"))
        errors, _ = audit(self.index(), [row, child])
        self.assertIn("swing-ref-1", str(errors))
        self.assertIn("1/2", str(errors))
        child["binding"] = dict(binding, localId=23)
        self.assertEqual(([], []), audit(self.index(), [row, child]))
        self.motion.write_text("%YAML 1.1\n" + first + first)
        child["binding"] = binding
        self.assertFalse(audit(self.index(), [row, child])[0])

    def test_candidate_filter_and_advice_skip_placed_and_unregistered_files(self):
        manifest = self.root / "designs/asset-manifest.json"
        manifest.parent.mkdir()
        rows = [self.row, dict(id="placed", path=self.row["placeholder"], status="placed"),
                dict(id="unused", status="pending", placeholder="Assets/Actor.prefab")]
        manifest.write_text(json.dumps(rows))
        with patch.object(asset_impact, "ROOT", self.root), patch.object(asset_impact, "project_files", return_value=[
                p.relative_to(self.root) for p in self.root.rglob("*.meta")]), redirect_stdout(io.StringIO()) as out, \
                patch("sys.argv", ["asset_impact", "--candidate", "--json"]):
            self.assertEqual(0, asset_impact.main())
        result = json.loads(out.getvalue())
        self.assertEqual(["swing"], [r["id"] for r in result])
        hint = result[0]["suggestion"]
        self.assertEqual("promote", hint["route"])
        self.assertIn("プレビュー", hint["next"])
        self.assertNotIn("--apply", hint["next"])

    def test_address_only_material_is_a_candidate_without_a_slot(self):
        self.clip.unlink()
        self.put("Assets/PLACEHOLDER_Floor.mat", "a", "material")
        self.motion.write_text("%YAML 1.1\n")
        row = dict(id="floor", status="pending", placeholder="Assets/PLACEHOLDER_Floor.mat")
        info = report(self.index(), [row], row)
        self.assertEqual("promote", info["suggestion"]["route"])
        self.assertEqual(["addressable"], info["warnings"])

    def test_visual_candidate_needs_combat_label_and_all_references_to_be_visual(self):
        self.clip.unlink()
        self.put("Assets/PLACEHOLDER_Body.prefab", "a", "body")
        self.motion.write_text("%YAML 1.1\n")
        row = dict(id="body", status="pending", placeholder="Assets/PLACEHOLDER_Body.prefab")

        def info():
            return report(self.index(), [row], row)

        self.assertFalse(info().get("suggestion"))
        visual = "  visualPrefabReference:\n    m_AssetGUID: " + "a" * 32 + "\n"
        room = self.put("Assets/Room.unity", "9", visual * 2)
        hint = info()["suggestion"]
        self.assertEqual("visual", hint["route"])
        self.assertIn("promote", hint["next"])
        for other in [self.ref("a"), visual.replace("visualPrefabReference", "prefabReference")]:
            room.write_text("%YAML 1.1\n" + visual + other)
            self.assertFalse(info().get("suggestion"))
        room.write_text("%YAML 1.1\n" + visual)
        group = self.root / "Assets/AddressableAssetsData/AssetGroups/Battle.asset"
        group.write_text(group.read_text().replace("combat-presentation", "other"))
        self.assertFalse(info().get("suggestion"))

    def test_incomplete_or_missing_sources_are_not_silently_verified(self):
        self.row.update(status="placed", path="Assets/Unknown.fbx")
        self.assertTrue(audit(self.index(), [self.row])[1])
        self.row["binding"] = dict(guid="f" * 32, localId=1, assetHash="", targetHash="")
        self.assertTrue(audit(self.index(), [self.row])[0])

    def test_scene_object_without_file_does_not_match_other_missing_assets(self):
        row = dict(id="actor", status="pending", target=dict(file="Assets/Forest.unity", object="[PLACEHOLDER] actor"))
        info = report(self.index(), [self.row, row], row)
        self.assertIn("manual", info["warnings"])
        self.assertEqual(["Assets/Forest.unity"], info["scenes"])
        self.assertFalse(info["references"])

    def test_dependency_of_placeholder_requires_replacement_order(self):
        child = dict(id="texture", status="pending", target=dict(file=self.row["placeholder"]))
        info = report(self.index(), [self.row, child], self.row)
        self.assertEqual(["texture"], info["dependentIds"])

    def regression_data(self):
        design = self.root / "designs"
        design.mkdir()
        (design / "asset-manifest.json").write_text(json.dumps([dict(self.row, feature="Sword")]))
        tests = self.root / "Assets/Tests/PlayMode/Swings.Failure.cs"
        tests.parent.mkdir(parents=True)
        tests.write_text("namespace Game.Tests { // class Fake {}\n"
                         "public partial class Combat { [UnityTest] public IEnumerator Hit() {} } }")
        path = dict(key="attack", steps=[dict(file="Assets/Forest.unity")],
                    tests=["Assets/Tests/PlayMode/Swings.Failure.cs"],
                    verification_hashes={"Assets/Move.asset": "old"})
        (design / "call-paths.json").write_text(json.dumps([dict(feature="Sword", path=path)]))
        (self.root / "ProjectSettings").mkdir()
        (self.root / "ProjectSettings/ProjectVersion.txt").write_text("m_EditorVersion: 6000.7.0f1")
        return tests

    def test_regression_reports_importer_cycles_shared_uses_and_real_fixture(self):
        self.regression_data()
        self.put("Assets/Shared.unity", "f", self.ref("c"))
        self.put("Assets/Texture.png", "1", "")
        with Path(str(self.clip) + ".meta").open("a") as stream:
            stream.write(self.ref("1"))
        import asset_regression as regression
        result = regression.select(self.index(), ["Assets/Texture.png.meta"], self.root)
        self.assertEqual("Game.Tests.Combat", result["filters"]["PlayMode"])
        self.assertFalse(result["directFilters"])
        direct = regression.select(self.index(), ["Assets/PLACEHOLDER_Swing.anim"], self.root)
        self.assertEqual("Game.Tests.Combat", direct["directFilters"]["PlayMode"])
        self.assertEqual(["Assets/Forest.unity", "Assets/Shared.unity"], result["scenes"])
        self.assertIn("Assets/PLACEHOLDER_Swing.anim.meta", str(result["reasons"]))
        self.assertIn("Assets/Forest.unity", str(result["reasons"]))
        self.assertIn("検証", str(result["review"]))
        self.assertIn("未登録", str(result["review"]))

    def test_regression_uses_the_feature_of_a_scene_marker_without_a_source_file(self):
        import asset_regression as regression
        self.regression_data()
        marker = dict(id="scene-sword", status="pending", feature="Sword",
                      target=dict(file="Assets/Forest.unity", object="Knight"))
        manifest = self.root / "designs/asset-manifest.json"
        manifest.write_text(json.dumps([marker, dict(marker, id="scene-door", feature="Door")]))
        paths = self.root / "designs/call-paths.json"
        entries = json.loads(paths.read_text())
        entries[0]["path"]["steps"] = [dict(file="Assets/Weapon.cs")]
        entries[0]["path"]["verification_hashes"] = {}
        paths.write_text(json.dumps(entries))
        data = regression.select(self.index(), ["Assets/Forest.unity.meta"], self.root)
        self.assertEqual({"PlayMode": "Game.Tests.Combat"}, data["directFilters"])
        self.assertIn("scene-sword", str(data["reasons"]["Sword/attack"]))
        self.assertIn("scene-door", str(data["review"]))
        single = regression.select(self.index(), ["Assets/Forest.unity"], self.root, asset_id="scene-door")
        self.assertFalse(single["candidates"])
        self.assertIn("scene-door", str(single["review"]))
        # 別素材の変更を経由しただけなら、シーン内の目印まで変更したとは限らない。
        indirect = regression.select(self.index(), ["Assets/Move.asset"], self.root)
        self.assertFalse(indirect["directFilters"])
        self.assertNotIn("scene-sword", str(indirect["reasons"]))

    def test_regression_follows_moved_test_guid_even_when_old_name_is_reused(self):
        import subprocess
        import asset_regression as regression
        tests = self.regression_data()
        meta = Path(str(tests) + ".meta")
        meta.write_text("guid: " + "9" * 32 + "\n")

        def git(*args):
            subprocess.run(["git", "-c", "user.name=test", "-c", "user.email=test@example.org",
                            *args], cwd=self.root, check=True)

        git("init", "-q")
        git("add", ".")
        git("commit", "-qm", "before")
        self.clip.unlink()
        moved = self.root / "Assets/Tests/EditMode/New.cs"
        moved.parent.mkdir()
        meta.rename(str(moved) + ".meta")
        moved.write_text("namespace Game.Tests { class Moved { [Test] public void Hit() {} } }")
        tests.write_text("class Other { [Test] public void Unrelated() {} }")
        meta.write_text("guid: " + "8" * 32 + "\n")
        git("add", "-A")
        git("commit", "-qm", "after")
        before, _ = regression.compare(self.root, "HEAD~", "HEAD")
        self.assertEqual({"EditMode": "Game.Tests.Moved"}, before["filters"])
        self.assertIn("Swings.Failure.cs", str(before["review"]))
        self.assertIn("EditMode/New.cs", str(before["review"]))

        moved.unlink()
        Path(str(moved) + ".meta").unlink()
        git("add", "-A")
        git("commit", "-qm", "remove")
        before, _ = regression.compare(self.root, "HEAD~2", "HEAD")
        self.assertFalse(before["filters"])
        self.assertIn("GUID", str(before["review"]))

    def test_regression_old_reference_and_deleted_test_do_not_become_pass(self):
        import subprocess
        tests = self.regression_data()
        def git(*args):
            return subprocess.check_output(["git", *args], cwd=self.root).decode().strip()
        git("init", "-q")
        git("add", ".")
        git("-c", "user.name=test", "-c", "user.email=test@example.org", "commit", "-qm", "before")
        self.clip.rename(self.clip.with_name("Moved.anim"))
        Path(str(self.clip) + ".meta").rename(self.clip.with_name("Moved.anim.meta"))
        self.motion.unlink()
        tests.unlink()
        git("add", "-A")
        git("-c", "user.name=test", "-c", "user.email=test@example.org", "commit", "-qm", "after")
        import asset_regression as regression
        before, after = regression.compare(self.root, "HEAD~", "HEAD")
        self.assertEqual(git("rev-parse", "HEAD~"), before["commit"])
        self.assertIn("Assets/Forest.unity", before["scenes"])
        self.assertIn("Assets/Moved.anim", after["changes"])
        self.assertNotIn("Game.Tests.Combat", str(before["filters"]))
        self.assertIn("Swings.Failure.cs", str(before["review"]))

    def test_regression_address_and_results_are_separate_from_selection(self):
        self.regression_data()
        import asset_regression as regression
        result = regression.select(self.index(), ["Assets/AddressableAssetsData/AssetGroups/Battle.asset"], self.root)
        self.assertIn("motion/swing", str(result["reasons"]))
        self.assertIn("動的", str(result["review"]))
        xml = self.root / "result.xml"
        xml.write_text('<test-run><test-case classname="Game.Tests.Combat" result="Failed"/>'
                       '<test-case classname="Game.Tests.Other" result="Passed"/></test-run>')
        self.assertEqual({"Game.Tests.Combat": {"Failed": 1}}, regression.results([result], [xml]))
        self.assertEqual({"Game.Tests.Combat": {}}, regression.results([result], []))
