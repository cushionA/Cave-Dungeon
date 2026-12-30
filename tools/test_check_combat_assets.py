"""実物の戦闘 Addressables と配置ファイルのコピーを壊し、交換後の見落としを再現する。"""

from pathlib import Path
import re
import shutil
import tempfile
import unittest

import check_combat_assets as combat
from check_authoring import records, ref
from check_ui import guid


ROOT = Path(__file__).resolve().parents[1]
DATA = Path("Assets/MyAsset/Data")
GROUP = Path("Assets/AddressableAssetsData/AssetGroups/Combat_Presentation.asset")
SETTINGS = GROUP.parent.parent / "AddressableAssetSettings.asset"
SCHEMA = GROUP.parent / "Schemas/Combat_Presentation_BundledAssetGroupSchema.asset"
SCENE = Path("Assets/Scenes/ExpeditionMock3DScene.unity")
ATTACK = DATA / "PLACEHOLDER_ExpeditionHealingArrow3D.asset"


# 本番への交換でファイル名が変わっても、配置中の参照を検査する。
def direct(path, role):
    return re.search(rf"^ +{role}: *\n +m_AssetGUID: ([0-9a-f]{{32}})", (ROOT / path).read_text(), re.M)[1]


BOLT = direct(ATTACK, "projectilePrefabReference")
ACTOR = direct(SCENE, "prefabReference")
BODY = direct(SCENE, "visualPrefabReference")
SENTINEL = re.search(r"m_GUID: (\w+)\n    m_Address: combat/summon/cave-sentinel-body", (ROOT / GROUP).read_text())[1]
SKIN = DATA / "FieldRoute/EngineerHi3D/Prefabs/EngineerChief.prefab"


class CombatAssetTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        text = (ROOT / GROUP).read_text()
        assets = combat.asset_paths(ROOT)
        cls.prefabs = {key: path.relative_to(ROOT) for key, path in assets.items()
                       if path.suffix == ".prefab" and key in text}
        cls.dependencies = {key: assets[key].relative_to(ROOT) for path in (cls.prefabs[SENTINEL], cls.prefabs[BODY], SKIN)
                            for key in re.findall(r"guid: (\w+)", (ROOT / path).read_text()) if key in assets}

    def test_project_assets_and_scene_instances(self):
        report = combat.check(ROOT)
        self.assertEqual(report["errors"], [])
        self.assertEqual({row["field"] for row in report["references"]}, {
            "prefabReference", "visualPrefabReference", "hitEffectReference",
            "effectPrefabReference", "projectilePrefabReference"})
        self.assertTrue(all(row["address"] and row["prefab"] for row in report["references"]))

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        for path in [SETTINGS, GROUP, SCHEMA, SCENE, ATTACK, *self.prefabs.values(), *self.dependencies.values(),
                     Path("Assets/MyAsset/Runtime/Character/CharacterActor3D.cs")]:
            (self.root / path).parent.mkdir(exist_ok=True, parents=True)
            for file in [path, Path(str(path) + ".meta")]:
                shutil.copyfile(ROOT / file, self.root / file)

    def change(self, path, old, new):
        file = self.root / path
        text = file.read_text()
        self.assertIn(old, text)
        file.write_text(text.replace(old, new, 1))

    def errors(self):
        return "\n".join(combat.check(self.root)["errors"])

    def test_variant_actor_and_optional_empty_reference(self):
        self.assertEqual(self.errors(), "")
        self.change(ATTACK, "m_AssetGUID: " + BOLT, "m_AssetGUID: ''")
        self.assertEqual(self.errors(), "")

    def test_summon_needs_an_actor_even_when_the_visual_guid_exists(self):
        self.change(SCENE, "m_AssetGUID: " + ACTOR, "m_AssetGUID: ''")
        errors = self.errors()
        self.assertIn("speciesPrefabs", errors)
        self.assertIn("prefabReference", errors)
        self.assertIn(SCENE.as_posix(), errors)

    def test_direct_summon_fallback_works_without_a_guid_block(self):
        scene = ROOT / "Assets/Scenes/ExpeditionQuest3DTestScene.unity"
        text = scene.read_text()
        (self.root / SCENE).write_text(text)
        self.assertEqual("", self.errors())
        # 召喚本体の直接参照を消し、表示用 GUID もなくして早期 return を検査する。
        direct = re.search(r"^    prefab: \{fileID: [^0].*$", text, re.M)[0]
        text = text.replace(direct, "    prefab: {fileID: 0}").replace("m_AssetGUID:", "omitted:")
        (self.root / SCENE).write_text(text)
        self.assertIn("speciesPrefabs", self.errors())

    def test_boss_phase_add_needs_serialized_guid_even_if_test_prefab_is_populated(self):
        self.change(SCENE, "  phaseAddSpawners: []",
                    "  phaseAddSpawners:\n  - id: wave-one\n    prefabReference:\n      m_AssetGUID:\n"
                    "    _directPrefab: {fileID: 7}\n    spawnPoint: {fileID: 8}")
        self.assertIn("phaseAddSpawners", self.errors())

    def test_override_requires_both_summon_fields_to_be_explicitly_empty(self):
        def override(name):
            return ("    - target: {fileID: 8, guid: " + "a" * 32 + ", type: 3}\n"
                    f"      propertyPath: 'speciesPrefabs.Array.data[0].{name}'\n"
                    "      value: \n      objectReference: {fileID: 0}\n")

        header = "%YAML 1.1\n--- !u!1001 &7\nPrefabInstance:\n  m_Modification:\n    m_Modifications:\n"
        guid_only = header + override("prefabReference.m_AssetGUID")
        (self.root / SCENE).write_text(guid_only)
        self.assertEqual("", self.errors())
        (self.root / SCENE).write_text(guid_only + override("prefab"))
        self.assertIn("speciesPrefabs", self.errors())
        (self.root / SCENE).write_text(guid_only.replace("speciesPrefabs", "phaseAddSpawners"))
        self.assertIn("phaseAddSpawners", self.errors())

    def test_renaming_the_prefab_with_its_meta_preserves_the_address(self):
        path = self.root / self.prefabs[BOLT]
        renamed = path.with_name("ArrowAfterExchange.prefab")
        path.rename(renamed)
        Path(str(path) + ".meta").rename(Path(str(renamed) + ".meta"))
        report = combat.check(self.root)
        self.assertEqual([], report["errors"])
        row = next(r for r in report["references"] if r["guid"] == BOLT)
        self.assertEqual(renamed.relative_to(self.root).as_posix(), row["prefab"])

    def test_inactive_projectile_is_not_loaded(self):
        self.change(ATTACK, "hasProjectile: 1", "hasProjectile: 0")
        self.change(ATTACK, BOLT, "not-active")
        self.assertEqual("", self.errors())

    def actor_variant(self):
        return next(path for path in self.prefabs.values() if "m_SourcePrefab:" in (ROOT / path).read_text()
                    and ACTOR in (ROOT / path).read_text())

    def test_actor_needs_an_enabled_controller_on_the_same_root(self):
        base = self.prefabs[ACTOR]
        docs = list(records((ROOT / base).read_text()))
        body = next(doc for doc in docs if doc.kind == "CharacterController")
        child = next(doc.owner for doc in docs if doc.kind == "Transform" and doc.owner != body.owner)
        for old, new in [("m_Enabled: 1", "m_Enabled: 0"), (body.owner, child)]:
            with self.subTest(old=old):
                shutil.copyfile(ROOT / base, self.root / base)
                self.change(base, body.text, body.text.replace(old, new))
                errors = self.errors()
                self.assertIn("CharacterController", errors)
                self.assertIn(base.as_posix(), errors)
                self.assertIn(self.actor_variant().as_posix(), errors)

    def test_variant_cannot_disable_or_remove_the_inherited_controller(self):
        variant = self.actor_variant()
        source = (ROOT / self.prefabs[ACTOR]).read_text()
        body = next(doc.id for doc in records(source) if doc.kind == "CharacterController")
        target = f"{{fileID: {body}, guid: {ACTOR}, type: 3}}"
        for old, new in [
            ("    m_Modifications:\n", f"    m_Modifications:\n    - target: {target}\n"
             "      propertyPath: m_Enabled\n      value: 0\n      objectReference: {fileID: 0}\n"),
            ("    m_RemovedComponents: []", f"    m_RemovedComponents:\n    - {target}"),
        ]:
            with self.subTest(old=old):
                shutil.copyfile(ROOT / variant, self.root / variant)
                self.change(variant, old, new)
                errors = self.errors()
                self.assertIn("CharacterController", errors)
                self.assertIn(variant.as_posix(), errors)
                self.assertNotIn(self.prefabs[ACTOR].as_posix(), errors)

    def test_variant_that_removes_the_only_actor_breaks_summoning(self):
        variant = self.actor_variant()
        source = (ROOT / self.prefabs[ACTOR]).read_text()
        actor = next(doc.id for doc in records(source) if doc.kind == "CharacterActor3D")
        self.change(variant, "    m_RemovedComponents: []",
                    f"    m_RemovedComponents:\n    - {{fileID: {actor}, guid: {ACTOR}, type: 3}}")
        self.assertIn("CharacterActor3D", self.errors())

    def test_actor_must_reference_the_actual_script(self):
        script = ROOT / "Assets/MyAsset/Runtime/Character/CharacterActor3D.cs"
        self.change(self.prefabs[ACTOR], guid(script), "0" * 32)
        self.assertIn("CharacterActor3D", self.errors())

    def test_missing_prefab_and_invalid_guid_identify_the_source(self):
        (self.root / self.prefabs[BOLT]).unlink()
        self.assertIn("projectilePrefabReference", self.errors())
        self.change(ATTACK, BOLT, "bad-guid")
        errors = self.errors()
        self.assertIn("bad-guid", errors)
        self.assertIn(ATTACK.as_posix(), errors)

    def test_settings_must_link_to_the_group(self):
        self.change(SETTINGS, guid(ROOT / GROUP), "a" * 32)
        self.assertIn("projectilePrefabReference", self.errors())

    def test_schema_must_be_attached_to_this_group(self):
        self.change(GROUP, guid(ROOT / SCHEMA), "b" * 32)
        self.assertIn("projectilePrefabReference", self.errors())

    def test_schema_controls_addresses_guids_labels_and_build(self):
        original = (self.root / SCHEMA).read_bytes()
        for key in ("m_IncludeInBuild", "m_IncludeAddressInCatalog", "m_IncludeGUIDInCatalog", "m_IncludeLabelsInCatalog"):
            with self.subTest(key=key):
                (self.root / SCHEMA).write_bytes(original)
                self.change(SCHEMA, key + ": 1", key + ": 0")
                self.assertIn(key, self.errors())

    def test_labels_must_exist_on_entry_and_in_settings(self):
        original = (self.root / GROUP).read_bytes()
        for label in ("combat-presentation", "projectile-visual"):
            with self.subTest(label=label):
                (self.root / GROUP).write_bytes(original)
                self.change(GROUP, "    - " + label, "    - unrelated")
                self.assertIn(label, self.errors())
        (self.root / GROUP).write_bytes(original)
        self.change(SETTINGS, "    - projectile-visual", "    - unrelated")
        self.assertIn("projectile-visual", self.errors())

    def test_empty_address_and_duplicate_guid_do_not_count(self):
        original = (self.root / GROUP).read_bytes()
        self.change(GROUP, "m_Address: combat/projectile/bolt-3d", "m_Address: ")
        self.assertIn("projectilePrefabReference", self.errors())
        (self.root / GROUP).write_bytes(original)
        self.change(GROUP, BODY, BOLT)
        self.assertIn("projectilePrefabReference", self.errors())

    def test_summon_actor_and_visual_are_not_interchangeable(self):
        original = (self.root / SCENE).read_bytes()
        self.change(SCENE, "m_AssetGUID: " + ACTOR, "m_AssetGUID: " + BODY)
        self.assertIn("CharacterActor3D", self.errors())
        (self.root / SCENE).write_bytes(original)
        self.change(SCENE, "m_AssetGUID: " + BODY, "m_AssetGUID: " + ACTOR)
        self.assertIn("visualPrefabReference", self.errors())

    def test_sentinel_needs_its_visual_even_when_another_species_already_uses_the_asset(self):
        original = (self.root / SCENE).read_bytes()
        self.change(SCENE, "m_AssetGUID: " + SENTINEL, "m_AssetGUID: " + BODY)
        self.assertIn("ShotAnchor", self.errors())
        (self.root / SCENE).write_bytes(original)
        self.change(SCENE, "m_AssetGUID: " + SENTINEL, "m_AssetGUID: ''")
        self.assertIn("visualPrefabReference", self.errors())

    def test_sentinel_needs_playback_and_active_direct_children(self):
        path = self.prefabs[SENTINEL]
        docs = list(records((ROOT / path).read_text()))
        display = next(d.kind for d in docs if d.kind in ("MeshRenderer", "SkinnedMeshRenderer"))
        for kind in ["CharacterAnimationController", "Animator", display]:
            with self.subTest(kind=kind):
                shutil.copyfile(ROOT / path, self.root / path)
                doc = next(d for d in docs if d.kind == kind)
                self.change(path, doc.text, doc.text.replace("m_Enabled: 1", "m_Enabled: 0"))
                errors = self.errors()
                self.assertIn(kind, errors)
                self.assertIn(path.as_posix(), errors)
        shutil.copyfile(ROOT / path, self.root / path)
        controller = next(d.fields["m_Controller"] for d in docs if d.kind == "Animator")
        self.change(path, controller, controller.replace("fileID: " + ref(controller)[0], "fileID: 9100001"))
        self.assertIn("m_Controller", self.errors())
        for name in ["ShotAnchor", "Body"]:
            node = next(d for d in docs if d.fields.get("m_Name") == name)
            for old, new in [(f"m_Name: {name}", "m_Name: Renamed"), ("m_IsActive: 1", "m_IsActive: 0")]:
                with self.subTest(name=name, change=old):
                    shutil.copyfile(ROOT / path, self.root / path)
                    self.change(path, node.text, node.text.replace(old, new))
                    self.assertIn(name, self.errors())

    def test_visual_renderer_needs_a_mesh_and_material_assets(self):
        for key in [BODY, SENTINEL]:
            path = self.prefabs[key]
            docs = list(records((ROOT / path).read_text()))
            renderer = next(d for d in docs if d.kind in ("MeshRenderer", "SkinnedMeshRenderer"))
            mesh = next(d for d in docs if d.owner == renderer.owner and "m_Mesh" in d.fields)
            material = next(combat.rows(renderer.text, "m_Materials")).strip()
            for field, value in [("m_Mesh", mesh.fields["m_Mesh"]), ("m_Materials", material)]:
                with self.subTest(key=key, field=field):
                    shutil.copyfile(ROOT / path, self.root / path)
                    self.change(path, value, "{fileID: 0}")
                    self.assertIn(field, self.errors())
            shutil.copyfile(ROOT / path, self.root / path)
            if dependency := self.dependencies.get(ref(material)[1]):
                (self.root / dependency).unlink()
                self.assertIn("m_Materials", self.errors())
                shutil.copyfile(ROOT / dependency, self.root / dependency)

    def test_skin_accepts_a_rig_and_requires_local_bones(self):
        path = self.prefabs[BODY]
        skin = next(d for d in records((ROOT / SKIN).read_text()) if d.kind == "SkinnedMeshRenderer")
        shutil.copyfile(ROOT / SKIN, self.root / path)
        self.assertEqual("", self.errors())
        for name, value in [("m_RootBone", skin.fields["m_RootBone"]),
                            ("m_Bones", next(combat.rows(skin.text, "m_Bones")).strip()),
                            ("m_Mesh", skin.fields["m_Mesh"])]:
            with self.subTest(name=name):
                shutil.copyfile(ROOT / SKIN, self.root / path)
                self.change(path, skin.text, skin.text.replace(value, "{fileID: 0}"))
                self.assertIn(name, self.errors())

    def test_ignores_unrelated_fields_and_empty_overrides_but_checks_assigned_override(self):
        text = """%YAML 1.1
--- !u!1001 &6
PrefabInstance:
  m_Modification:
    m_Modifications:
    - target: {fileID: 8, guid: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, type: 3}
      propertyPath: 'speciesPrefabs.Array.data[0].visualPrefabReference.m_AssetGUID'
      value: unset
      objectReference: {fileID: 0}
--- !u!114 &5
MonoBehaviour:
  otherReference:
    m_AssetGUID: unrelated
"""
        (self.root / SCENE).write_text(text)
        errors = self.errors()
        self.assertIn("unset", errors)
        self.assertNotIn("unrelated", errors)
        (self.root / SCENE).write_text(text.replace("value: unset", "value: "))
        self.assertEqual(self.errors(), "")


if __name__ == "__main__":
    unittest.main()
