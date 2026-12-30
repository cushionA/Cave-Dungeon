"""素材台帳の代表欄を Unity Text と照合し、別の物体や欄への取り違えを再現する。"""

import json
from pathlib import Path
import re
import tempfile
import unittest

import asset_targets
from asset_impact import AssetIndex
from asset_promote import MANIFEST, ROOT, TYPES, target_property
from check_ui import guid, included_addresses


class AssetTargetTests(unittest.TestCase):
    def test_registered_material_and_clip_targets_resolve_current_asset(self):
        errors = []
        catalog = included_addresses(ROOT, errors)
        self.assertEqual([], errors)
        registered = {value for group in catalog.values() for value in group}
        checked = set()
        for row in json.loads((ROOT / MANIFEST).read_text(encoding="utf-8-sig")):
            target = row.get("target")
            path = row.get("placeholder" if row["status"] == "pending" else "path")
            if not target or not path or Path(path).suffix not in (".mat", ".anim"):
                continue
            with self.subTest(asset=row["id"]):
                asset = ROOT / path
                identifier = guid(asset)
                self.assertTrue(asset.is_file() and identifier, path)
                if identifier not in registered:
                    continue
                checked.add(asset.suffix)
                local = TYPES[asset.suffix][-1]
                # 交換後の台帳は Renderer の配列添字も記録する。
                prop = target["property"]
                probe = dict(target, property="m_Materials") if re.fullmatch(r"m_Materials\.Array\.data\[\d+\]", prop) else target
                resolved = target_property(ROOT / target["file"], probe, local, identifier)
                if prop != "m_Materials":
                    self.assertEqual(prop, resolved)
        self.assertEqual({".anim", ".mat"}, checked)


class PendingTargetTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.asset = "Assets/Attack.asset"
        self.key = "a" * 32
        self.link = "{fileID: 11400000, guid: " + self.key + ", type: 2}"
        self.other = self.link.replace(self.key, "b" * 32)
        self.save(self.asset, self.key, "--- !u!114 &11400000\nMonoBehaviour:\n  m_Name: Attack\n"
                  "  m_EditorClassIdentifier: Game.Core::Game.Core.AttackInfo\n  persistentId: " + self.key + "\n")
        self.scene = "Assets/Bridge.unity"
        self.target = dict(file=self.scene, object="Bridge/B", component="EncounterCombatant3D", property="attack")
        self.row = dict(id="bridge-melee", status="pending", placeholder=self.asset, target=self.target)
        self.save(self.scene, "c" * 32, """--- !u!1 &1
GameObject:
  m_Name: Bridge
  m_Component:
  - component: {fileID: 2}
--- !u!4 &2
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 0}
""" + self.actor("A", 10, self.other) + self.actor("B", 20, self.link))

    def save(self, path, guid, contents):
        file = self.root / path
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text("%YAML 1.1\n" + contents, encoding="utf-8")
        Path(str(file) + ".meta").write_text("guid: " + guid + "\n", encoding="utf-8")

    def actor(self, name, number, attack):
        return f"""--- !u!1 &{number}
GameObject:
  m_Name: {name}
  m_Component:
  - component: {{fileID: {number+1}}}
  - component: {{fileID: {number+2}}}
--- !u!4 &{number+1}
Transform:
  m_GameObject: {{fileID: {number}}}
  m_Father: {{fileID: 2}}
--- !u!114 &{number+2}
MonoBehaviour:
  m_GameObject: {{fileID: {number}}}
  m_EditorClassIdentifier: GameCode::Game.Runtime.EncounterCombatant3D
  attack: {attack}
  second: {self.other}
"""

    def check(self, *rows):
        index = AssetIndex(self.root, [p.relative_to(self.root) for p in self.root.rglob("*.meta")])
        return asset_targets.check(index, rows or [self.row])

    def test_same_scene_reference_on_another_guard_does_not_count(self):
        self.assertEqual([], self.check())
        for change in [dict(object="Bridge/A"), dict(object="B"), dict(file="Assets/Gone.unity"),
                       dict(component=""), dict(component="CharacterActor3D"), dict(property="second"),
                       dict(property="- {fileID"), dict(property="missing")]:
            with self.subTest(**change):
                errors = self.check(dict(self.row, target=self.target | change))
                self.assertIn("bridge-melee", "\n".join(errors))

    def test_persistent_id_is_not_an_asset_reference(self):
        self.target.update(file=self.asset, object="Attack", component="AttackInfo", property="persistentId")
        self.assertIn("persistentId", "\n".join(self.check()))

    def test_shared_references_and_nested_arrays_follow_editor_resolution(self):
        self.save("Assets/Book.asset", "d" * 32, f"""--- !u!114 &11400000
MonoBehaviour:
  m_Name: Book
  m_EditorClassIdentifier: Game.Core::Game.Core.EquipmentDefinition
  combo:
  - attacks:
    - {self.other}
  - attacks:
    - {self.link}
  fx:
  - sound: {self.link}
  - sound: {self.link}
  second: {self.link}
""")
        self.target.update(file="Assets/Book.asset", object="Book", component="EquipmentDefinition")
        for path in ["combo.attacks", "combo.Array.data[1].attacks.Array.data[0]", "fx.Array.data[1].sound", "second"]:
            with self.subTest(path=path):
                self.target["property"] = path
                self.assertEqual([], self.check())
        for path in ["combo.Array.data[0].attacks.Array.data[0]", "combo.attacks.Array.data[0]",
                     "fx.sound", "fx.Array.data[2].sound"]:
            with self.subTest(path=path):
                self.target["property"] = path
                self.assertIn(path, "\n".join(self.check()))

    def test_two_pending_ids_cannot_own_the_same_resolved_slot(self):
        other = dict(self.row, id="bridge-copy")
        self.assertIn("bridge-copy", "\n".join(self.check(self.row, other)))

    def test_missing_local_id_does_not_match_an_existing_guid(self):
        scene = self.root / self.scene
        original = scene.read_text()
        for value in ("0", "123"):
            scene.write_text(original.replace("fileID: 11400000", "fileID: " + value))
            self.assertIn("bridge-melee", "\n".join(self.check()))

    def test_native_reference_must_identify_the_right_type_in_the_same_file(self):
        # URP の AssetVersion や AnimatorState の ID でも GUID と fileID 自体は解決できる。
        for suffix, kind, class_id, local, other_class, other_kind in [
            (".mat", "Material", 21, 2100000, 114, "MonoBehaviour"),
            (".anim", "AnimationClip", 74, 7400000, 114, "MonoBehaviour"),
            (".controller", "AnimatorController", 91, 9100000, 1102, "AnimatorState"),
        ]:
            with self.subTest(kind=kind):
                asset = "Assets/Visual" + suffix
                guid = f"{class_id:032x}"
                wrong = "-9008826003428203091"
                self.save(asset, guid, f"--- !u!{other_class} &{wrong}\n{other_kind}:\n  m_Name: Extra\n"
                          f"--- !u!{class_id} &{local}\n{kind}:\n  m_Name: Visual\n")
                target = dict(file="Assets/Settings.asset", object="Settings", component="Settings", property="visual")
                row = dict(self.row, placeholder=asset, target=target)
                settings = ("--- !u!114 &11400000\nMonoBehaviour:\n  m_Name: Settings\n"
                            "  m_EditorClassIdentifier: GameCode::Game.Runtime.Settings\n"
                            f"  visual: {{fileID: {local}, guid: {guid}, type: 2}}\n")
                self.save(target["file"], "d" * 32, settings)
                self.assertEqual([], self.check(row))
                self.save(target["file"], "d" * 32, settings.replace(f"fileID: {local}", f"fileID: {wrong}"))
                self.assertIn("fileID " + wrong, "\n".join(self.check(row)))

    def test_markers_and_unassigned_assets_do_not_need_an_editable_slot(self):
        marker = dict(id="guard", status="pending", target=dict(file=self.scene, object="Bridge/A"))
        pending = dict(id="future", status="pending", placeholder=self.asset)
        self.assertEqual([], self.check(marker, pending, dict(self.row, status="placed", target=dict(property="old"))))
        marker["target"]["object"] = "Missing"
        self.assertIn("guard", "\n".join(self.check(marker)))

    def test_ambiguous_hierarchy_is_not_a_valid_editor_target(self):
        path = self.root / self.scene
        path.write_text(path.read_text() + self.actor("B", 30, self.other))
        self.assertIn("Bridge/B", "\n".join(self.check()))

    def test_prefab_variant_checks_the_named_component_override(self):
        self.save("Assets/Guard.prefab", "d" * 32, self.actor("Old", 50, self.other).replace(
            "m_Father: {fileID: 2}", "m_Father: {fileID: 0}"))
        self.target.update(file="Assets/Named.prefab", object="Guard")
        source = "d" * 32
        variant = f"""--- !u!1001 &23
PrefabInstance:
  m_Modification:
    m_TransformParent: {{fileID: 0}}
    m_Modifications:
    - target: {{fileID: 50, guid: {source}, type: 3}}
      propertyPath: m_Name
      value: Guard
      objectReference: {{fileID: 0}}
    - target: {{fileID: 52, guid: {source}, type: 3}}
      propertyPath: attack
      value:
      objectReference: {self.link}
    m_RemovedComponents: []
  m_SourcePrefab: {{fileID: 100100000, guid: {source}, type: 3}}
"""
        self.save(self.target["file"], "e" * 32, variant)
        self.assertEqual([], self.check())
        for old, new in [("fileID: 52", "fileID: 51"), ("propertyPath: attack", "propertyPath: second"),
                         ("value: Guard", "value: New"),
                         ("m_RemovedComponents: []", f"m_RemovedComponents:\n    - {{fileID: 52, guid: {source}, type: 3}}")]:
            with self.subTest(old=old):
                self.save(self.target["file"], "e" * 32, variant.replace(old, new))
                self.assertIn("bridge-melee", "\n".join(self.check()))

    def test_orphan_component_does_not_belong_to_game_object(self):
        scene = self.root / self.scene
        scene.write_text(scene.read_text().replace("  - component: {fileID: 22}\n", ""))
        self.assertIn("bridge-melee", "\n".join(self.check()))

    def test_diagnostic_shows_the_actual_asset_in_the_wrong_slot(self):
        self.save("Assets/Other.asset", "b" * 32, "--- !u!114 &11400000\nMonoBehaviour:\n  m_Name: Other\n")
        self.target["object"] = "Bridge/A"
        self.assertIn("Assets/Other.asset", "\n".join(self.check()))

    def test_ci_dialogue_manager_checks_source_and_component_ids(self):
        self.target.update(object="Dialogue Manager", component="DialogueSystemController", property="initialDatabase")
        source = "58ac37417e60e534f91138088a3e6f70"
        instance = f"""--- !u!1001 &42
PrefabInstance:
  m_Modification:
    m_TransformParent: {{fileID: 0}}
    m_Modifications:
    - target: {{fileID: 11426072, guid: {source}, type: 3}}
      propertyPath: initialDatabase
      value:
      objectReference: {self.link}
  m_SourcePrefab: {{fileID: 100100000, guid: {source}, type: 3}}
"""
        self.save(self.scene, "d" * 32, instance)
        self.assertEqual([], self.check())
        for value in (source, "11426072"):
            self.save(self.scene, "d" * 32, instance.replace(value, "1" * len(value)))
            self.assertIn("initialDatabase", "\n".join(self.check()))

    def test_empty_object_slot_is_for_a_component_without_a_previous_asset(self):
        scene = self.root / self.scene
        blank = dict(id="blank", status="pending", target=self.target)
        self.assertIn("blank", "\n".join(self.check(blank)))
        scene.write_text(scene.read_text().replace(self.link, "{fileID: 0}"))
        self.assertEqual([], self.check(blank))
        self.assertIn("bridge-melee", "\n".join(self.check()))

    def test_audio_source_uses_the_editable_resource_instead_of_a_legacy_copy(self):
        clip = self.root / "Assets/Bell.wav"
        (self.root / "Assets/Bell.wav.meta").write_text("guid: " + "b"*32 + "\nAudioImporter:\n")
        clip.write_bytes(b"")
        link = self.other.replace("11400000", "8300000")
        scene = self.root / self.scene
        scene.write_text(scene.read_text().replace("EncounterCombatant3D", "AudioSource")
                         .replace("second: " + self.other, "m_audioClip: " + link + "\n  m_Resource: " + link))
        audio = dict(self.row, placeholder="Assets/Bell.wav",
                     target=self.target | {"component": "AudioSource", "property": "m_audioClip"})
        self.assertIn("m_Resource", "\n".join(self.check(audio)))
        audio["target"]["property"] = "m_Resource"
        self.assertEqual([], self.check(audio))

    def test_audio_clip_uses_the_imported_local_id(self):
        scene = self.root / self.scene
        source = scene.read_text()
        for ext in (".wav", ".mp3", ".ogg", ".aiff"):
            with self.subTest(ext=ext):
                name = "Assets/Bell" + ext
                clip = self.root / name
                meta = self.root / (name + ".meta")
                clip.write_bytes(b"")
                meta.write_text("guid: " + "b" * 32 + "\nAudioImporter:\n")
                audio = dict(self.row, placeholder=name, target=self.target | {"property": "second"})
                scene.write_text(source)
                self.assertIn("fileID", "\n".join(self.check(audio)))
                scene.write_text(source.replace(self.other, self.other.replace("11400000", "8300000")))
                self.assertEqual([], self.check(audio))
                clip.unlink()
                meta.unlink()

    def test_actor_on_a_variant_has_a_derived_file_id(self):
        base = self.actor("Actor", 50, self.other).replace("m_Father: {fileID: 2}", "m_Father: {fileID: 0}")
        self.save("Assets/Actor.prefab", "d" * 32, base.replace("EncounterCombatant3D", "CharacterActor3D"))
        self.save("Assets/Aid.prefab", "b" * 32, """--- !u!1001 &84
PrefabInstance:
  m_Modification:
    m_TransformParent: {fileID: 0}
    m_RemovedComponents: []
  m_SourcePrefab: {fileID: 100100000, guid: dddddddddddddddddddddddddddddddd, type: 3}
""")
        target = dict(self.row, placeholder="Assets/Aid.prefab", target=self.target | {"property": "second"})
        scene = self.root / self.scene
        original = scene.read_text()
        scene.write_text(original.replace(self.other, self.other.replace("11400000", str(84 ^ 52))))
        self.assertEqual([], self.check(target))
        scene.write_text(original.replace(self.other, self.other.replace("11400000", "52")))
        self.assertIn("fileID", "\n".join(self.check(target)))
