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
