import csv
from contextlib import redirect_stderr, redirect_stdout
import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch


import master_data

HIT = "1" * 32
MOTION = "2" * 32
SECOND = "3" * 32
ACTOR = "4" * 32
MOTION_REF = "{fileID: -9000000000000000001, guid: " + MOTION + ", type: 2}"
HIT_REF = "{fileID: 11400000, guid: " + HIT + ", type: 2}"
ATTACK = r"""  attackName: "\u5263"
  motion: %s
  mpCost: 1
  damageMultiplier: 1
  projectileInfo:
    hasProjectile: 1
    speed: 4
    lifetime: 3
  movement:
    speed: 7
  attack3D:
    shape: 3
    projectileRadius: 0.2
    targetLayers:
      m_Bits: 256
""" % MOTION_REF


class MasterDataTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.data = self.root / "Assets/MyAsset/Data"
        self.data.mkdir(parents=True)
        self.scenes = self.root / "Assets/Scenes"
        self.scenes.mkdir()
        self.layers = self.root / "ProjectSettings/TagManager.asset"
        self.layers.parent.mkdir()
        self.layers.write_text("TagManager:\n  layers:\n  - Default\n" + "  - \n  -\n" * 2 +
                               "  - UI\n  - Ground\n  - Player\n  - Enemy\n  - Companion\n")
        self.scripts = {}
        for i, kind in enumerate(("AttackInfo", "MotionDefinition", "CharacterInfo",
                                  "CompanionController3D", "EncounterCombatant3D", "EquipmentDefinition",
                                  "CharacterActor3D", "ActionDefinition")):
            guid = f"{100+i:032x}"
            script = self.data / f"{kind}.cs"
            script.touch()
            self.meta(script, guid)
            self.scripts[kind] = guid
        self.asset("Motion", MOTION, "MotionDefinition", "", "-9000000000000000001")
        self.first = self.asset("Slash", HIT, "AttackInfo", f"  persistentId: {HIT}\n" + ATTACK)
        self.second = self.asset("Mage", SECOND, "CharacterInfo", "  maxHp: 10\n  maxMp: 5\n")

    def meta(self, path, guid):
        Path(str(path) + ".meta").write_text(f"guid: {guid}\n", encoding="utf-8")

    def document(self, name, kind, fields, file_id="11400000"):
        namespace = "GameCode::Game.Runtime" if kind.endswith("3D") else "Game.Core::Game.Core"
        return (f"--- !u!114 &{file_id}\nMonoBehaviour:\n"
                f"  m_Script: {{fileID: 11500000, guid: {self.scripts[kind]}, type: 3}}\n"
                f"  m_Name: {name}\n  m_EditorClassIdentifier: {namespace}.{kind}\n" + fields)

    def asset(self, name, guid, kind, fields, file_id="11400000"):
        source = self.data / (name + ".asset")
        self.meta(source, guid)
        body = "%YAML 1.1\n" + self.document(name, kind, fields, file_id)
        source.write_bytes(body.replace("\n", "\r\n").encode())
        return source

    def invoke(self, *args, fail=False):
        current = Path.cwd()
        try:
            os.chdir(self.root)
            out, err = io.StringIO(), io.StringIO()
            with redirect_stdout(out), redirect_stderr(err):
                result = master_data.main([str(v) for v in args])
        finally:
            os.chdir(current)
        if fail:
            self.assertNotEqual(0, result, out.getvalue())
            return err.getvalue() + out.getvalue()
        self.assertEqual(0, result, err.getvalue())
        return out.getvalue()

    def rewrite(self, before, after):
        data = self.first.read_bytes()
        self.assertIn(before.encode(), data)
        self.first.write_bytes(data.replace(before.encode(), after.encode()))

    def export(self):
        return list(csv.DictReader(io.StringIO(self.invoke("list", "--format", "csv"))))

    def csv_path(self, rows):
        path = self.root / "balance.csv"
        with path.open("w", encoding="utf-8-sig", newline="") as target:
            writer = csv.DictWriter(target, fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
        return path

    def test_query_names_overrides_and_usage_locations(self):
        self.invoke("check")
        rows = json.loads(self.invoke("list", "--type", "AttackInfo", "--query", "剣"))
        self.assertEqual([HIT], [row["guid"] for row in rows])
        self.assertIn("Motion.asset", self.invoke("refs", "Slash"))
        self.assertIn("Slash.asset", self.invoke("refs", MOTION))
        prefab = self.data / "Foe.prefab"
        self.meta(prefab, ACTOR)
        prefab.write_text("%YAML 1.1\n" + self.document("Foe", "EncounterCombatant3D",
                          f"  attack: {HIT_REF}\n  attackRange: 2\n", "80"))
        scene = self.scenes / "Room.unity"
        scene.write_text("%YAML 1.1\n--- !u!1001 &3\nPrefabInstance:\n  m_Modification:\n"
                         "    m_Modifications:\n"
                         f"    - target: {{fileID: 80, guid: {ACTOR}, type: 3}}\n"
                         "      propertyPath: attackRange\n      value: 5\n      objectReference: {fileID: 0}\n"
                         f"  m_SourcePrefab: {{fileID: 100100000, guid: {ACTOR}, type: 3}}\n")
        self.assertIn("Foe.prefab", self.invoke("refs", HIT))
        placed = json.loads(self.invoke("ai", "--query", "Room"))
        self.assertEqual(1, len(placed))
        self.assertEqual("5", placed[0]["attackRange"])
        self.assertIn("剣", str(placed[0]))
        self.invoke("check")

    def test_variant_combines_inherited_attack_and_room_override(self):
        source = self.data / "Foe.prefab"
        self.meta(source, ACTOR)
        source.write_text("%YAML 1.1\n" + self.document("Foe", "EncounterCombatant3D",
                          f"  attack: {HIT_REF}\n  attackRange: 2\n", "80"))
        variant = self.data / "Alpha.prefab"
        self.meta(variant, "5" * 32)
        instance = ("%YAML 1.1\n--- !u!1001 &3\nPrefabInstance:\n  m_Modification:\n"
                    "    m_Modifications:\n"
                    "    - target: {fileID: 80, guid: " + ACTOR + ", type: 3}\n"
                    "      propertyPath: attackRange\n      value: 5\n      objectReference: {fileID: 0}\n"
                    "  m_SourcePrefab: {fileID: 100100000, guid: " + ACTOR + ", type: 3}\n")
        variant.write_text(instance)
        scene = self.scenes / "Room.unity"
        placed = instance.replace(ACTOR, "5" * 32).replace("fileID: 80", "fileID: 83").replace("value: 5", "value: 9")
        scene.write_text(placed)
        rows = json.loads(self.invoke("ai", "--query", "Room"))
        self.assertEqual(1, len(rows))
        self.assertEqual("9", rows[0]["attackRange"])
        self.assertEqual(HIT, rows[0]["attackGuid"])
        scene.write_text(placed.replace("propertyPath: attackRange", "propertyPath: attack"))
        self.assertIn("Room.unity", self.invoke("check", fail=True))

    def test_ai_uses_script_guid_when_editor_class_identifier_is_empty(self):
        path = self.data / "Foe.prefab"
        self.meta(path, ACTOR)
        body = self.document("Foe", "EncounterCombatant3D", f"  attack: {HIT_REF}\n  attackRange: 2\n")
        body = "%YAML 1.1\n" + body.replace("GameCode::Game.Runtime.EncounterCombatant3D", "")
        path.write_text(body)
        ai = json.loads(self.invoke("ai"))
        self.assertEqual([HIT], [row["attackGuid"] for row in ai])
        path.write_text(body.replace("attackRange: 2", "attackRange: 0"))
        self.assertIn("Foe.prefab", self.invoke("check", fail=True))

    def test_ai_rejects_an_unresolved_script_even_with_an_editor_class_identifier(self):
        path = self.scenes / "Foe.unity"
        body = self.document("Foe", "EncounterCombatant3D", f"  attack: {HIT_REF}\n  attackRange: 2\n")
        path.write_text("%YAML 1.1\n" + body.replace("fileID: 11500000", "fileID: 0"))
        self.assertIn("Foe.unity", self.invoke("check", fail=True))

    def test_companion_prefers_persistent_id_and_checks_legacy_slot(self):
        path = self.scenes / "Ally.unity"

        def write(identifier, index):
            fields = ("  tactics:\n    modes:\n    - modeName: 魔法\n      actions:\n"
                      f"      - execType: 1\n        actionDefinitionId: {identifier}\n"
                      f"        paramId: {index}\n  attacks:\n  - {HIT_REF}\n")
            path.write_text("%YAML 1.1\n" + self.document("Sister", "CompanionController3D", fields))

        write(HIT, 9)
        self.invoke("check")
        write("", 0)
        self.invoke("check")
        for identifier, index in [(SECOND, 0), ("", 1), ("", -1)]:
            write(identifier, index)
            self.assertIn("Ally.unity", self.invoke("check", fail=True))
        write(HIT, 0)
        path.write_text(path.read_text() + "  - " + HIT_REF + "\n")
        self.assertIn("Ally.unity", self.invoke("check", fail=True))

    def test_check_rejects_wrong_id_broken_links_and_invalid_projectiles(self):
        original = self.first.read_bytes()
        for before, after in [(HIT, SECOND), (MOTION, HIT), (MOTION, "0" * 32),
                              ("-9000000000000000001", "-1"), ("hasProjectile: 1", "hasProjectile: 0"),
                              ("m_Bits: 256", "m_Bits: 0"), ("speed: 4", "speed: .nan"),
                              ("projectileRadius: 0.2", "projectileRadius: 0"),
                              ("mpCost: 1", "mpCost: 1\n  mpCost: 2"),
                              ("m_Script: {fileID: 11500000", "m_Script: {fileID: 0"),
                              ("m_Script: {fileID: 11500000", "m_Script: {fileID: 11500001"),
                              (self.scripts["AttackInfo"], self.scripts["CharacterInfo"])]:
            with self.subTest(after=after):
                self.first.write_bytes(original)
                self.rewrite(before, after)
                self.assertIn("Slash.asset", self.invoke("check", fail=True))
        self.first.write_bytes(original)
        self.meta(self.second, HIT)
        self.assertIn(HIT, self.invoke("check", fail=True))

    def test_equipment_checks_combos_without_requiring_optional_overrides(self):
        path = self.asset("Sword", "6" * 32, "EquipmentDefinition",
                          "  _weaponActions:\n    lightCombo:\n    - " + HIT_REF + "\n    heavy: {fileID: 0}\n")
        self.invoke("check")
        path.write_text(path.read_text().replace(HIT, SECOND))
        self.assertIn("Sword.asset", self.invoke("check", fail=True))

    def test_target_layers_require_at_least_one_current_body_layer(self):
        original = self.first.read_bytes()
        for mask in (128, 256, 512, 896, 288, 4294967295):
            self.first.write_bytes(original)
            self.rewrite("m_Bits: 256", f"m_Bits: {mask}")
            self.invoke("check")
        for mask in (32, 64, 96):
            with self.subTest(mask=mask):
                self.first.write_bytes(original)
                self.rewrite("m_Bits: 256", f"m_Bits: {mask}")
                self.assertIn("targetLayers", self.invoke("check", fail=True))
        self.first.write_bytes(original)
        self.layers.write_text(self.layers.read_text().replace("  - Enemy", "  - Wall\n  - Enemy"))
        self.assertIn("targetLayers", self.invoke("check", fail=True))

    def test_transitions_accept_actions_and_attacks_but_need_real_destinations(self):
        action = "5" * 32
        self.asset("Dodge", action, "ActionDefinition", f"  persistentId: {action}\n  motion: {MOTION_REF}\n")
        original = self.first.read_text() + f"  transitions:\n  - trigger: 8\n    next: {HIT_REF}\n  - trigger: 9\n"
        self.first.write_text(original + f"    next: {HIT_REF.replace(HIT, action)}\n")
        self.invoke("check")
        for dest in ("", "    next: {fileID: 0}\n", f"    next: {MOTION_REF}\n"):
            with self.subTest(dest=dest):
                self.first.write_text(original + dest)
                self.assertIn("transitions[1].next", self.invoke("check", fail=True))

    def test_body_motion_requires_a_pair_only_when_authored(self):
        path = self.scenes / "Actor.unity"
        actor = "%YAML 1.1\n" + self.document("Body", "CharacterActor3D", "  attackMotions:")
        path.write_text(actor + " []\n")
        self.invoke("check")
        binding = f"\n  - attack: {HIT_REF}\n    motion: {MOTION_REF}\n"
        path.write_text(actor + binding)
        self.invoke("check")
        for source, target, field in ((HIT_REF, MOTION_REF, "attack"), (MOTION_REF, "{fileID: 0}", "motion")):
            with self.subTest(field=field):
                path.write_text(actor + binding.replace(source, target))
                self.assertIn(f"attackMotions[0].{field}", self.invoke("check", fail=True))

    def test_prefab_overrides_are_checked_against_inherited_motion_and_tactic(self):
        prefab = self.data / "Sister.prefab"
        self.meta(prefab, ACTOR)
        body = self.document("Body", "CharacterActor3D",
                             f"  attackMotions:\n  - attack: {HIT_REF}\n    motion: {MOTION_REF}\n", "81")
        ally = self.document("Sister", "CompanionController3D",
                             f"  attacks:\n  - {HIT_REF}\n  tactics:\n    modes:\n    - modeName: 近接\n"
                             f"      actions:\n      - execType: 0\n        actionDefinitionId: {HIT}\n", "82")
        prefab.write_text("%YAML 1.1\n" + body + ally)
        path = self.scenes / "Room.unity"

        def place(component, prop, pointer):
            path.write_text("%YAML 1.1\n--- !u!1001 &3\nPrefabInstance:\n  m_Modification:\n    m_Modifications:\n"
                            f"    - target: {{fileID: {component}, guid: {ACTOR}, type: 3}}\n"
                            f"      propertyPath: {prop}\n      value:\n      objectReference: {pointer}\n"
                            f"  m_SourcePrefab: {{fileID: 100100000, guid: {ACTOR}, type: 3}}\n")

        place(81, "attackMotions.Array.data[0].motion", MOTION_REF)
        self.invoke("check")
        other = "5" * 32
        self.asset("Other", other, "AttackInfo", f"  persistentId: {other}\n" + ATTACK)
        for component, prop, pointer in ((81, "attackMotions.Array.data[0].motion", HIT_REF),
                                         (82, "attacks.Array.data[0]", HIT_REF.replace(HIT, other)),
                                         (82, "'attacks.Array.data[0]'", "{fileID: 0}")):
            with self.subTest(prop=prop):
                place(component, prop, pointer)
                self.assertIn("Room.unity", self.invoke("check", fail=True))

    def test_reference_to_subasset_in_same_file(self):
        path = self.data / "Motion.asset"
        path.write_text(path.read_text() + self.document(
            "Other", "MotionDefinition", "  linked: {fileID: -9000000000000000001}\n"))
        result = json.loads(self.invoke("refs", MOTION + ":11400000"))
        self.assertEqual("Motion", result["outgoing"][0]["name"])
        self.assertIn("linked", self.invoke("refs", MOTION + ":-9000000000000000001"))

    def test_editor_lock_and_concurrent_edit_leave_original_untouched(self):
        old = self.first.read_bytes()
        path = self.csv_path([dict(next(row for row in self.export() if row["guid"] == HIT), mpCost="5")])
        lock = self.root / "Temp/UnityLockfile"
        lock.parent.mkdir()
        lock.touch()
        self.invoke("patch", path)
        self.invoke("patch", path, "--apply", fail=True)
        self.assertEqual(old, self.first.read_bytes())
        lock.unlink()
        self.rewrite("movement:", "movement: ")
        self.invoke("patch", path, "--apply", fail=True)
        self.assertIn(b"mpCost: 1", self.first.read_bytes())

    def test_patch_preview_apply_and_stale_replay(self):
        old = self.first.read_bytes()
        rows = self.export()
        for row in rows:
            if row["guid"] == HIT:
                row["projectileInfo.speed"] = "6.5"
                row["mpCost"] = "5"
            if row["guid"] == SECOND:
                row["maxHp"] = "40"
        path = self.csv_path(rows)
        self.assertIn("6.5", self.invoke("patch", path))
        self.assertEqual(old, self.first.read_bytes())
        self.invoke("patch", path, "--apply")
        self.assertEqual(old.replace(b"speed: 4", b"speed: 6.5").replace(b"mpCost: 1", b"mpCost: 5"),
                         self.first.read_bytes())
        self.assertIn(b"maxHp: 40", self.second.read_bytes())
        self.invoke("patch", path, "--apply", fail=True)
        self.invoke("check")

    def test_patch_requires_full_apply_option(self):
        original = self.first.read_bytes()
        row = next(row for row in self.export() if row["guid"] == HIT)
        path = self.csv_path([dict(row, mpCost="5")])
        for option in ("--a", "--app"):
            with self.subTest(option=option):
                with self.assertRaises(SystemExit) as error:
                    self.invoke("patch", path, option)
                self.assertEqual(2, error.exception.code)
                self.assertEqual(original, self.first.read_bytes())

    def test_rejects_invalid_batch_before_any_write(self):
        originals = [self.first.read_bytes(), self.second.read_bytes()]
        rows = {row["guid"]: row for row in self.export()}
        mage = dict(rows[SECOND], maxHp="20")
        for key, value in [("mpCost", "-1"), ("mpCost", "1.1"), ("mpCost", "9999999999"),
                           ("mpCost", "1\n  attack: 9"), ("damageMultiplier", "nan"),
                           ("damageMultiplier", "1e40"), ("damageMultiplier", "1e-60"),
                           ("projectileInfo.speed", "0"), ("maxHp", "10"), ("path", "../../other"),
                           ("sha256", "bad"), ("persistentId", SECOND), ("mpCost", "")]:
            with self.subTest(key=key, value=value):
                attack = dict(rows[HIT], **{key: value})
                columns = dict(mage)
                columns.setdefault(key, "")
                self.invoke("patch", self.csv_path([columns, attack]), "--apply", fail=True)
                self.assertEqual(originals, [self.first.read_bytes(), self.second.read_bytes()])
        self.invoke("patch", self.csv_path([mage, mage]), "--apply", fail=True)
        self.assertEqual(originals[1], self.second.read_bytes())

    def test_csv_formula_guard_and_numeric_notation(self):
        self.rewrite(r'"\u5263"', '"=1+2"')
        rows = self.export()
        attack = next(v for v in rows if v["guid"] == HIT)
        self.assertFalse(attack["name"].startswith("="))
        self.invoke("patch", self.csv_path(rows))
        attack["mpCost"] = "011"
        self.invoke("patch", self.csv_path(rows), "--apply", fail=True)

    def test_mid_batch_io_failure_rolls_back(self):
        rows = {row["guid"]: row for row in self.export()}
        path = self.csv_path([dict(rows[HIT], mpCost="3"), dict(rows[SECOND], maxHp="42")])
        originals = [self.first.read_bytes(), self.second.read_bytes()]
        replace = os.replace
        calls = []

        def fail_second(src, dest):
            calls.append(dest)
            if len(calls) == 2:
                raise OSError("failure")
            replace(src, dest)

        with patch("os.replace", fail_second):
            self.invoke("patch", path, "--apply", fail=True)
        self.assertGreaterEqual(len(calls), 3)
        self.assertEqual(originals, [self.first.read_bytes(), self.second.read_bytes()])


if __name__ == "__main__":
    unittest.main()
