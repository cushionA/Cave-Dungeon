"""実際の番人用スロットから GUID、ラベル、配置先の契約を検査する。"""
import json
from pathlib import Path
import tempfile
import unittest

from asset_impact import fingerprint
import visual_promote


class VisualPromoteTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.old = Path("Assets/PLACEHOLDER_Sentinel.prefab")
        self.new = Path("Assets/Trial/Sentinel.prefab")
        self.dest = Path("Assets/Sentinel.prefab")
        self.scene = Path("Assets/Room.unity")
        (self.root / self.new.parent).mkdir(parents=True)
        data = "%YAML 1.1\n--- !u!1 &99\nGameObject:\n  m_Name: PLACEHOLDER_CaveSentinelAidBody3D\n"
        for file, name, guid in ((self.old, "PLACEHOLDER_Sentinel", "a"), (self.new, "Sentinel", "b")):
            (self.root / file).write_text(data.replace("PLACEHOLDER_CaveSentinelAidBody3D", name))
            (self.root / (str(file) + ".meta")).write_text("guid: " + guid * 32)
        self.receipt = self.root / "Library/CaveVisuals" / ("b" * 32 + ".json")
        self.receipt.parent.mkdir(parents=True)
        self.receipt.write_text(json.dumps({"template": self.old.as_posix(), "path": self.new.as_posix(),
                                           "files": {p.as_posix(): fingerprint(self.root / p) for p in (self.old, self.new)}}))
        self.refs = [dict(file=self.scene.as_posix(), line=3, localId=None)]
        self.reference = "%YAML 1.1\n    visualPrefabReference:\n      m_AssetGUID: " + "a" * 32 + "\n      m_SubObjectName:\n      m_SubObjectType:\n      m_SubObjectGUID:\n"
        (self.root / self.scene).write_text(self.reference)

    def run_plan(self):
        return visual_promote.replacement(self.root, self.old, self.new, self.dest, self.refs)

    def test_unchanged_model_with_visual_references_only(self):
        self.assertEqual((self.root / self.new).read_bytes(), self.run_plan())

    def test_missing_receipt_changed_geometry_or_file_reference(self):
        self.refs[0]["localId"] = "42"
        with self.assertRaises(ValueError):
            self.run_plan()
        self.refs[0]["localId"] = None
        path = self.root / self.new
        original = path.read_bytes()
        path.write_bytes(original + b"\n")
        with self.assertRaises(ValueError):
            self.run_plan()
        path.write_bytes(original)
        self.receipt.unlink()
        with self.assertRaises(ValueError):
            self.run_plan()

    def test_actor_instead_of_visual_and_named_subobject_are_rejected(self):
        for text in (self.reference.replace("visualPrefabReference", "prefabReference"),
                     self.reference.replace("m_SubObjectName:", "m_SubObjectName: child"),
                     self.reference.replace("a" * 32, "d" * 32)):
            (self.root / self.scene).write_text(text)
            with self.assertRaises(ValueError):
                self.run_plan()
