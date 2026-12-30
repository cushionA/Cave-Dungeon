"""参照元と Addressables を書き換えずに仮ファイルを交換・復旧する。"""

import json
from contextlib import redirect_stderr
from io import StringIO
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import asset_promote as promote
from asset_impact import AssetIndex, audit, fingerprint

CLIP = """%YAML 1.1
--- !u!74 &7400000
AnimationClip:
  m_Name: PLACEHOLDER_Run
  serializedVersion: 8
  m_Legacy: 0
  m_EulerCurves:
  - curve:
      m_Curve:
      - time: 0
        value: {x: 1, y: 0, z: 2}
    path: Body/Arm
  m_SampleRate: 60
  m_AnimationClipSettings:
    m_StartTime: 0
    m_StopTime: 0.2
    m_LoopTime: 0
  m_Events: []
"""
MATERIAL = """%YAML 1.1
--- !u!21 &2100000
Material:
  serializedVersion: 8
  m_Name: PLACEHOLDER_Run
  m_Shader: {fileID: 4800000, guid: 12345678123456781234567812345678, type: 3}
  m_Parent: {fileID: 0}
  m_SavedProperties:
    m_Floats:
    - _Shine: 0.4
"""
VERSION = """--- !u!114 &-100
MonoBehaviour:
  m_Name:
  m_EditorClassIdentifier: Unity.RenderPipelines.Universal.Editor::UnityEditor.Rendering.Universal.AssetVersion
  version: 11
"""


class PromotionTests(unittest.TestCase):
    def put(self, rel, text, guid, importer=""):
        file = self.root / rel
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text(text, encoding="utf-8")
        self.meta(file).write_text("guid: " + guid * 32 + "\n" + importer)
        return file

    @staticmethod
    def meta(file):
        return Path(str(file) + ".meta")

    def setUp(self):
        working = tempfile.TemporaryDirectory()
        self.addCleanup(working.cleanup)
        self.root = Path(working.name).resolve()
        folder = "Assets/AddressableAssetsData/"
        self.settings = self.put(folder + "AddressableAssetSettings.asset",
                                 "  m_GroupAssets:\n  - {fileID: 11400000, guid: " + "c" * 32 + ", type: 2}\n", "1")
        self.schema = self.put(folder + "AssetGroups/Schemas/Combat.asset",
                               "  m_IncludeAddressInCatalog: 1\n  m_IncludeInBuild: 1\n", "d")
        self.group = self.put(folder + "AssetGroups/Combat.asset",
                              "%YAML 1.1\n  - m_GUID: " + "a" * 32 + "\n    m_Address: hero/run\n"
                              "    m_SerializedLabels:\n    - combat\n    - body\n"
                              "  m_SchemaSet:\n    m_Schemas:\n"
                              "    - {fileID: 11400000, guid: " + "d" * 32 + ", type: 2}\n", "c")
        self.manifest = self.root / "designs/asset-manifest.json"
        self.manifest.parent.mkdir()
        self.setup_asset("Animation", ".anim", CLIP, CLIP.replace("PLACEHOLDER_Run", "Sprint").replace("x: 1", "x: 3"))
        ref = "{fileID: 7400000, guid: " + "a" * 32 + ", type: 2}"
        self.target = self.put("Assets/Move.asset",
                               "%YAML 1.1\n--- !u!114 &11400000\nMonoBehaviour:\n  m_Name: Move\n"
                               "  m_EditorClassIdentifier: Game.Core::Game.Core.MotionDefinition\n"
                               f"  info:\n    activeClip: {ref}\n", "e")
        self.other = self.put("Assets/Friend.prefab", "%YAML 1.1\n  clip: " + ref + "\n", "f")
        self.row.update(target=dict(file="Assets/Move.asset", object="Move", component="MotionDefinition",
                                    property="info.activeClip"))
        self.save()

    def setup_asset(self, kind, suffix, original, candidate):
        importer = "PrefabImporter:\n" if suffix == ".prefab" else (
            "NativeFormatImporter:\n  mainObjectFileID: " + ("2100000" if suffix == ".mat" else "7400000") + "\n")
        self.old = self.put("Assets/PLACEHOLDER_Run" + suffix, original, "a", importer)
        self.new = self.old.with_name("Run" + suffix)
        self.candidate = self.put("Assets/Trial/Run" + suffix, candidate, "b", importer)
        self.row = dict(id="run", feature="Player", type=kind, description="走る",
                        placeholder=self.old.relative_to(self.root).as_posix(), status="pending")
        self.save()

    def save(self):
        self.manifest.write_text(json.dumps([self.row], indent=2) + "\n")

    def run_tool(self, ticket=None):
        return promote.execute(self.root, "run", self.candidate.relative_to(self.root), ticket)

    def snapshot(self):
        return {path: path.read_bytes() for root in (self.root / "Assets", self.manifest.parent)
                for path in root.rglob("*") if path.is_file()}

    def test_shared_clip_keeps_guid_references_catalog_and_candidate_and_restores(self):
        before = self.snapshot()
        plan = self.run_tool()
        self.assertEqual(before, self.snapshot())
        self.assertEqual(["combat", "body"], plan["addresses"][0]["labels"])
        self.assertEqual(2, len(plan["references"]))
        result = self.run_tool(plan["ticket"])
        self.assertTrue(result["applied"])
        self.assertFalse(self.old.exists())
        self.assertFalse(self.meta(self.old).exists())
        self.assertEqual(before[self.meta(self.old)], self.meta(self.new).read_bytes())
        self.assertIn("m_Name: Run", self.new.read_text())
        self.assertIn("x: 3", self.new.read_text())
        for path in [self.candidate, self.meta(self.candidate), self.target, self.other, self.group]:
            self.assertEqual(before[path], path.read_bytes())
        rows = json.loads(self.manifest.read_text())
        self.assertEqual("placed", rows[0]["status"])
        self.assertEqual("Assets/Run.anim", rows[0]["path"])
        self.assertEqual(7400000, rows[0]["binding"]["localId"])
        index = AssetIndex(self.root, [file.relative_to(self.root) for file in self.root.rglob("*.meta")])
        self.assertEqual(([], []), audit(index, rows))
        promote.restore(self.root, plan["ticket"])
        self.assertEqual(before, self.snapshot())

    def test_no_writes_if_inputs_changed_or_editor_is_open(self):
        ticket = self.run_tool()["ticket"]
        for file in [self.group, self.settings, self.schema, self.candidate, self.old, self.meta(self.old),
                     self.meta(self.candidate), self.target, self.other, self.manifest]:
            with self.subTest(file=file):
                original = file.read_bytes()
                file.write_bytes(original + b"\n")
                before = self.snapshot()
                with self.assertRaises(ValueError):
                    self.run_tool(ticket)
                self.assertEqual(before, self.snapshot())
                file.write_bytes(original)
        lock = self.root / "Temp/UnityLockfile"
        lock.parent.mkdir()
        lock.touch()
        with self.assertRaises(ValueError):
            self.run_tool(ticket)
        self.assertFalse(self.new.exists())

    def test_abbreviated_option_is_not_permission_to_write(self):
        ticket = self.run_tool()["ticket"]
        with patch.object(promote, "ROOT", self.root), redirect_stderr(StringIO()), self.assertRaises(SystemExit):
            promote.main(["run", "Assets/Trial/Run.anim", "--app", ticket])
        self.assertFalse(self.new.exists())

    def test_refuses_duplicate_manifest_keys_and_path_based_use(self):
        original = self.manifest.read_text()
        self.manifest.write_text(original.replace('"id": "run"', '"id": "other", "id": "run"'))
        with self.assertRaises(ValueError):
            self.run_tool()
        self.manifest.write_text(original)
        self.put("Assets/Loader.cs", 'LoadAssetAtPath("Assets/PLACEHOLDER_Run.anim");', "2")
        with self.assertRaises(ValueError):
            self.run_tool()

    def test_destination_collision_and_symlink(self):
        ticket = self.run_tool()["ticket"]
        for file in [self.new, self.meta(self.new), self.new.with_name("run.anim")]:
            file.write_text("other")
            with self.assertRaises(ValueError):
                self.run_tool(ticket)
            self.assertEqual("other", file.read_text())
            file.unlink()
        self.new.symlink_to(self.candidate)
        with self.assertRaises(ValueError):
            self.run_tool(ticket)

    def test_reject_bad_clip_pointer_wrong_rig_timing_or_marker(self):
        original = self.candidate.read_text()
        for before, after in [("!u!74", "!u!21"), ("&7400000", "&0"), ("Body/Arm", "Other"),
                              ("m_StopTime: 0.2", "m_StopTime: 3"), ("m_Legacy: 0", "m_Legacy: 1"),
                              ("x: 3", "x: .nan"), ("Sprint", "Sprint\n  m_Name: Other"),
                              ("Sprint", "PLACEHOLDER_Test"), ("m_Events: []", "m_Events:\n  - time: 0")]:
            with self.subTest(after=after):
                self.candidate.write_text(original.replace(before, after))
                with self.assertRaises(ValueError):
                    self.run_tool()
        self.candidate.write_text(original)
        self.other.write_text(self.other.read_text().replace("7400000", "1234"))
        with self.assertRaises(ValueError):
            self.run_tool()

    def test_same_path_different_transform_curve_kind_or_count_is_incompatible(self):
        proposed = self.candidate.read_text()
        row = proposed.split("  m_EulerCurves:\n", 1)[1].split("  m_SampleRate:", 1)[0]
        for invalid in [proposed.replace("m_EulerCurves:", "m_PositionCurves:"),
                        proposed.replace(row, row + row)]:
            self.candidate.write_text(invalid)
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                self.run_tool()

    def test_float_curve_cannot_switch_script_with_same_named_field(self):
        for key in ("8", "9"):
            self.put("Assets/Code" + key + ".cs", "", key)
        curve = ("  m_FloatCurves:\n  - curve:\n      m_Curve: []\n    attribute: glow\n"
                 "    path: Body/Arm\n    classID: 114\n    script: {fileID: 11500000, guid: " + "8" * 32 + ", type: 3}\n")
        for path in (self.old, self.candidate):
            path.write_text(path.read_text().replace("  m_SampleRate:", curve + "  m_SampleRate:"))
        self.run_tool()
        self.candidate.write_text(self.candidate.read_text().replace("8" * 32, "9" * 32))
        with self.assertRaises(ValueError):
            self.run_tool()

    def test_missing_address_and_ambiguous_slot(self):
        self.schema.write_text("  m_IncludeAddressInCatalog: 0\n  m_IncludeInBuild: 1\n")
        with self.assertRaises(ValueError):
            self.run_tool()
        self.schema.write_text("  m_IncludeAddressInCatalog: 1\n  m_IncludeInBuild: 1\n")
        self.row["target"]["property"] = "info.preMotionClip"
        self.save()
        with self.assertRaises(ValueError):
            self.run_tool()

    def test_mid_batch_write_failure_restores_originals(self):
        before = self.snapshot()
        ticket = self.run_tool()["ticket"]
        real = promote.change

        def interrupt(path, old, new):
            if path == self.manifest:
                raise OSError("failure")
            real(path, old, new)

        with patch.object(promote, "change", interrupt), self.assertRaises(OSError):
            self.run_tool(ticket)
        self.assertEqual(before, self.snapshot())

    def test_restore_does_not_overwrite_other_edits_or_accept_external_paths(self):
        ticket = self.run_tool()["ticket"]
        self.run_tool(ticket)
        self.new.write_text("other")
        before = self.snapshot()
        for key in (ticket, "../../bad"):
            with self.assertRaises(ValueError):
                promote.restore(self.root, key)
            self.assertEqual(before, self.snapshot())

    def test_recovery_after_interruption_and_corrupt_archive(self):
        original = self.snapshot()
        ticket = self.run_tool()["ticket"]
        self.run_tool(ticket)
        self.manifest.write_bytes(original[self.manifest])
        self.meta(self.new).rename(self.meta(self.old))
        interrupted = self.snapshot()
        archive = self.root / promote.JOURNAL / (ticket + ".json")
        saved = archive.read_bytes()
        archive.write_bytes(saved + b"\n")
        with self.assertRaises(ValueError):
            promote.restore(self.root, ticket)
        self.assertEqual(interrupted, self.snapshot())
        archive.write_bytes(saved)
        promote.restore(self.root, ticket)
        self.assertEqual(original, self.snapshot())

    def test_wrong_shader_and_material_subasset_are_not_copied(self):
        for file in [self.old, self.candidate, self.other, self.target]:
            file.unlink()
            self.meta(file).unlink()
        candidate = MATERIAL.replace("PLACEHOLDER_Run", "New").replace("0.4", "0.6")
        self.setup_asset("Material", ".mat", MATERIAL + VERSION, candidate)
        for invalid in [candidate.replace("12345678", "dddddddd"), candidate + VERSION * 2,
                        candidate.replace("4800000", "0"), candidate + "--- !u!21 &222\nMaterial:\n"]:
            self.candidate.write_text(invalid)
            with self.assertRaises(ValueError):
                self.run_tool()

    def test_material_texture_cannot_point_to_scene_or_other_incompatible_type(self):
        for file in [self.old, self.candidate, self.other, self.target]:
            file.unlink()
            self.meta(file).unlink()
        candidate = MATERIAL.replace("PLACEHOLDER_Run", "New").replace(
            "    m_Floats:", "    m_TexEnvs:\n    - _MainTex:\n        m_Texture: {fileID: 2800000, guid: "
            + "7" * 32 + ", type: 3}\n    m_Floats:")
        self.setup_asset("Material", ".mat", MATERIAL + VERSION, candidate)
        self.put("Assets/Texture.png", "", "7")
        self.run_tool()
        self.put("Assets/Room.unity", "%YAML 1.1\n", "8")
        self.put("Assets/Wrong.asset", "%YAML 1.1\n--- !u!114 &2800000\nMonoBehaviour:\n", "9")
        for key in ("8", "9"):
            self.candidate.write_text(candidate.replace("7" * 32, key * 32))
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.run_tool()

    def test_material_only_registered_by_address_keeps_urp_subasset(self):
        for file in [self.old, self.candidate, self.other, self.target]:
            file.unlink()
            self.meta(file).unlink()
        self.setup_asset("Material", ".mat", MATERIAL + VERSION,
                         MATERIAL.replace("PLACEHOLDER_Run", "New").replace("0.4", "0.6"))
        ticket = self.run_tool()["ticket"]
        self.run_tool(ticket)
        self.assertIn("_Shine: 0.6", self.new.read_text())
        self.assertIn(VERSION, self.new.read_text())
        self.assertNotIn("binding", json.loads(self.manifest.read_text())[0])

    def test_material_without_final_newline_keeps_document_boundaries(self):
        for file in [self.old, self.candidate, self.other, self.target]:
            file.unlink()
            self.meta(file).unlink()
        self.setup_asset("Material", ".mat", MATERIAL + VERSION,
                         MATERIAL.replace("PLACEHOLDER_Run", "New").replace("0.4", "0.6").rstrip())
        ticket = self.run_tool()["ticket"]
        self.run_tool(ticket)
        saved = self.new.read_text()
        self.assertEqual([(doc.kind, doc.id) for doc in promote.records(MATERIAL + VERSION)],
                         [(doc.kind, doc.id) for doc in promote.records(saved)])
        self.assertIn("_Shine: 0.6\n" + VERSION, saved)

    def setup_visual(self):
        for file in [self.old, self.candidate, self.other, self.target]:
            file.unlink()
            self.meta(file).unlink()
        self.setup_asset("Prefab", ".prefab", "%YAML 1.1\nold", "%YAML 1.1\nnew")
        self.settings.write_text(self.settings.read_text() + "  m_LabelTable:\n    m_LabelNames:\n    - combat-presentation\n")
        self.group.write_text(self.group.read_text().replace("  - m_GUID:", "  m_SerializeEntries:\n  - m_GUID:")
                              .replace("    - combat\n", "    - combat-presentation\n"))
        self.schema.write_text(self.schema.read_text() + "  m_Group: {fileID: 11400000, guid: " + "c" * 32
                               + ", type: 2}\n  m_IncludeGUIDInCatalog: 1\n  m_IncludeLabelsInCatalog: 1\n")
        self.put("Assets/Room.unity", "%YAML 1.1\n  visualPrefabReference:\n    m_AssetGUID: " + "a" * 32
                 + "\n    m_SubObjectName:\n    m_SubObjectType:\n    m_SubObjectGUID:\n", "f")
        with self.assertRaises(ValueError):
            self.run_tool()
        receipt = self.root / "Library/CaveVisuals" / ("b" * 32 + ".json")
        receipt.parent.mkdir(parents=True)
        receipt.write_text(json.dumps(dict(template=self.row["placeholder"], path="Assets/Trial/Run.prefab",
                                           files={f.relative_to(self.root).as_posix(): fingerprint(f)
                                                  for f in (self.old, self.candidate)})))

    def test_prefab_uses_specialist_and_retains_address_only_row(self):
        self.setup_visual()
        ticket = self.run_tool()["ticket"]
        result = self.run_tool(ticket)
        self.assertEqual("Assets/Room.unity", result["references"][0]["file"])
        self.assertEqual(self.candidate.read_bytes(), self.new.read_bytes())
        self.assertNotIn("binding", json.loads(self.manifest.read_text())[0])
        promote.restore(self.root, ticket)
        self.assertTrue(self.old.exists())

    def test_prefab_restore_refuses_new_references_to_children(self):
        self.setup_visual()
        ticket = self.run_tool()["ticket"]
        self.run_tool(ticket)
        reference = "  child: {fileID: 4321, guid: " + "a" * 32 + ", type: 3}\n"
        for name, header in [("New.unity", "%YAML 1.1\n"), ("New.preset", "%YAML 1.1\n"),
                             ("New.lighting", "\ufeff%YAML 1.1\n")]:
            child = self.put("Assets/" + name, header + reference, "9")
            for has_meta in (True, False):
                if not has_meta:
                    self.meta(child).unlink()
                before = self.snapshot()
                with self.subTest(file=name, meta=has_meta), self.assertRaisesRegex(ValueError, name):
                    promote.restore(self.root, ticket)
                self.assertEqual(before, self.snapshot())
            child.unlink()
        promote.restore(self.root, ticket)

    def test_prefab_restore_also_checks_importer_remaps_without_yaml_header(self):
        self.setup_visual()
        ticket = self.run_tool()["ticket"]
        self.run_tool(ticket)
        model = self.put("Assets/Model.fbx", "", "9", "ModelImporter:\n  externalObjects:\n"
                         "  - second: {fileID: 4321, guid: " + "a" * 32 + ", type: 3}\n")
        before = self.snapshot()
        with self.assertRaisesRegex(ValueError, "Model.fbx.meta"):
            promote.restore(self.root, ticket)
        self.assertEqual(before, self.snapshot())
        self.meta(model).write_text("guid: " + "9" * 32 + "\n")
        promote.restore(self.root, ticket)

    def test_prefab_requires_guid_and_combat_labels_in_catalog(self):
        self.setup_visual()
        self.run_tool()
        for path, token in [(self.settings, "combat-presentation"), (self.group, "combat-presentation"),
                            (self.schema, "m_IncludeLabelsInCatalog: 1"), (self.schema, "m_IncludeGUIDInCatalog: 1"),
                            (self.schema, "c" * 32)]:
            original = path.read_text()
            path.write_text(original.replace(token, "other"))
            with self.subTest(path=path, token=token), self.assertRaises(ValueError):
                self.run_tool()
            path.write_text(original)


if __name__ == "__main__":
    unittest.main()
