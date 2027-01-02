"""実際の Prefab とシーンのコピーに設定漏れを作り、保存データからの検出を確かめる。"""

import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest

import check_authoring as guard


ROOT = Path(__file__).resolve().parents[1]
SCENES = ROOT / "Assets/Scenes"
DATA = ROOT / "Assets/MyAsset/Data/LongExpedition"
REACH = SCENES / "LongExpedition/Reach46.unity"
STREAM = SCENES / "StreamingAreaB3DTestScene.unity"
MOCK = SCENES / "ExpeditionMock3DScene.unity"
EVENT = SCENES / "ExpeditionEvent3DScene.unity"


class AuthoringTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = guard.Catalog(ROOT)

    def mutate(self, path, pattern, replacement):
        text = path.read_text(encoding="utf-8-sig")
        mutated, count = re.subn(pattern, replacement, text, count=1, flags=re.MULTILINE)
        self.assertEqual(count, 1, pattern)
        return guard.inspect(self.catalog, path, mutated)

    def assert_found(self, issues, code, field):
        self.assertIn((code, field), [(i["code"], i["field"]) for i in issues])

    def test_intentional_blanks_and_stripped_instances(self):
        for path in [STREAM, REACH, DATA / "LongExpeditionRelay.prefab", DATA / "LongExpeditionStall.prefab",
                     SCENES / "LongExpeditionTutorial.unity", SCENES / "ExpeditionMock3DScene.unity",
                     DATA.parent / "PLACEHOLDER_Knight3D.prefab"]:
            with self.subTest(path=path):
                self.assertEqual(guard.inspect(self.catalog, path, path.read_text(encoding="utf-8-sig")), [])

    def test_removed_component_and_empty_array_entry(self):
        path = DATA / "LongExpeditionRelay.prefab"
        issues = self.mutate(path, r"^  - component: .*\n(?=  - component: .*\n  m_Layer:)", "")
        self.assert_found(issues, "component", "m_Component")
        self.assert_found(issues, "require", "NpcInteraction3D")
        self.assert_found(self.mutate(path, r"^  - component: .*", "  - component: {fileID: 0}"),
                          "component", "m_Component")

    def test_missing_and_wrong_script(self):
        path = DATA / "LongExpeditionRelay.prefab"
        for value in ["{fileID: 0}", "{fileID: 11500000, guid: " + "f"*32 + ", type: 3}"]:
            self.assert_found(self.mutate(path, "^  m_Script: .*", "  m_Script: " + value), "script", "m_Script")

    def test_ability_gate_and_nonzero_required_asset_id(self):
        path = SCENES / "CharacterMotor3DTestScene.unity"
        self.assert_found(self.mutate(path, "  requiredAbility: .*", "  requiredAbility: 3"),
                          "ability", "requiredAbility")
        self.assert_found(self.mutate(path, r"(  knight: )\{fileID: .*", r"\g<1>{fileID: 0}"),
                          "reference", "knight")
        self.assert_found(self.mutate(SCENES / "ExpeditionMock3DScene.unity", r"(  m_Actions: \{fileID: )-?\d+", r"\g<1>0"),
                          "reference", "m_Actions")

    def test_script_guid_fallback_preserves_checks_without_class_hint(self):
        path = DATA / "LongExpeditionRelay.prefab"
        text = path.read_text(encoding="utf-8-sig").replace("GameCode::Game.Runtime.Lever3D", "")
        self.assertEqual(guard.inspect(self.catalog, path, text), [])
        self.assert_found(guard.inspect(self.catalog, path, text.replace("interactionType: 5", "interactionType: 1")),
                          "interaction", "interactionType")

    def test_explosion_requires_own_non_trigger(self):
        path = DATA / "PowderKeg.prefab"
        self.assert_found(self.mutate(path, r"  hitCollider: .*", "  hitCollider: {fileID: 0}"), "reference", "hitCollider")
        self.assert_found(self.mutate(path, r"  m_IsTrigger: 0", "  m_IsTrigger: 1"), "collider", "hitCollider")

    def test_explosion_checks_collider_overrides_per_instance(self):
        guid = next(key for key, path in self.catalog.assets.items() if path == DATA / "PowderKeg.prefab")
        prop = next(doc for doc in self.catalog.template(guid).values() if doc.kind == "ExplosiveProp3D")
        collider = guard.ref(prop.fields["hitCollider"])[0]
        for field, value in [("m_IsTrigger", "1"), ("m_Enabled", "0")]:
            with self.subTest(field=field):
                override = (f"    - target: {{fileID: {collider}, guid: {guid}, type: 3}}\n"
                            f"      propertyPath: {field}\n      value: {value}\n      objectReference: {{fileID: 0}}\n")
                issues = self.mutate(REACH, rf"(?=^    - target: .*guid: {guid},)", override)
                self.assert_found(issues, "collider", "hitCollider")
                self.assertEqual(len(issues), 1)
        self.assertEqual(guard.inspect(self.catalog, REACH, REACH.read_text(encoding="utf-8-sig")), [])

    def test_trigger_settings_and_destination(self):
        self.assert_found(self.mutate(STREAM, r"  m_IsTrigger: 1", "  m_IsTrigger: 0"), "trigger", "BoxCollider")
        self.assert_found(self.mutate(STREAM, r"  m_IsKinematic: 1", "  m_IsKinematic: 0"), "trigger", "Rigidbody")
        self.assert_found(self.mutate(STREAM, r"  sceneToUnload: .*", "  sceneToUnload: MissingScene"),
                          "scene", "sceneToUnload")

    def test_passage_barrier_is_a_solid_box_when_assigned(self):
        barrier = re.search(r"  passageBarrier: \{fileID: ([1-9]\d*)\}", REACH.read_text(encoding="utf-8-sig"))[1]
        pattern = rf"(^--- !u!65 &{barrier}\nBoxCollider:\n(?:  .*\n)*?  m_IsTrigger: )0"
        self.assert_found(self.mutate(REACH, pattern, r"\g<1>1"), "collider", "passageBarrier")

    def test_event_entry_needs_an_enabled_listener(self):
        for method in ("Play", "SaveCurrentSlot", "Collect"):
            pattern = rf"(m_MethodName: {method}\n(?:        .*\n)*?        m_CallState: )2"
            self.assert_found(self.mutate(MOCK, pattern, r"\g<1>0"), "interaction", "onInteracted")
        # Skip も実在するが、入口を起動できない。
        self.assert_found(self.mutate(MOCK, "m_MethodName: Play", "m_MethodName: Skip"), "interaction", "onInteracted")

    def test_events_check_the_receiver_and_its_actual_method(self):
        self.assert_found(self.mutate(MOCK, "m_MethodName: Play", "m_MethodName: PlayOld"), "event", "m_MethodName")
        self.assert_found(self.mutate(EVENT, "m_MethodName: Finish", "m_MethodName: FinishOld"), "event", "m_MethodName")
        self.assert_found(self.mutate(REACH, "value: MarkGlobalFlag", "value: OldFlag"), "event", "m_MethodName")
        pattern = r"m_Target: .*?(?=\n        m_TargetAssemblyTypeName: Game.Runtime.ExpeditionEventEntry3D)"
        self.assert_found(self.mutate(MOCK, pattern, "m_Target: {fileID: 1995592560}"), "event", "m_Target")

    def test_callback_signature_and_object_argument(self):
        for method in ("Play", "ApplyConfirmedDialogueMode"):
            pattern = rf"(m_MethodName: {method}\n        m_Mode: )0"
            self.assert_found(self.mutate(MOCK, pattern, r"\g<1>5"), "event", "m_Mode")
        pattern = r"m_ObjectArgument: .*?(?=\n          m_ObjectArgumentAssemblyTypeName: Game.Runtime.CompanionController3D)"
        for target in ("0", "1995592562"):
            self.assert_found(self.mutate(MOCK, pattern, "m_ObjectArgument: {fileID: " + target + "}"),
                              "event", "m_ObjectArgument")
        # 引数なしの静的呼び出しも有効。任意の通知はオフでよい。
        self.assertEqual([], self.mutate(MOCK, r"(m_MethodName: Play\n        m_Mode: )0", r"\g<1>1"))
        self.assertEqual([], self.mutate(MOCK, r"(m_MethodName: set_text\n(?:        .*\n)*?        m_CallState: )2",
                                         r"\g<1>0"))

    def test_entry_and_playback_must_be_ready(self):
        for path, component in [(MOCK, "ExpeditionEventEntry3D"), (EVENT, "ExpeditionEventPlayback3D"),
                                (MOCK, "ConsumablePickup3D"), (MOCK, "ExpeditionSavePoint3D")]:
            pattern = rf"m_Enabled: 1(?=\n(?:  .*\n){{3}}  m_EditorClassIdentifier: .*\.{component}$)"
            self.assert_found(self.mutate(path, pattern, "m_Enabled: 0"), "event", "m_Enabled")
        self.assert_found(self.mutate(EVENT, r"(PlayableDirector:\n(?:  .*\n)*?  m_Enabled: )1", r"\g<1>0"),
                          "event", "director")
        # カメラ自体はイベント開始時に有効化される。所属物体は最初から必要。
        self.assertEqual([], guard.inspect(self.catalog, EVENT, EVENT.read_text(encoding="utf-8-sig")))
        self.assert_found(self.mutate(EVENT, r"(m_Name: Expedition event camera\n(?:  .*\n)*?  m_IsActive: )1", r"\g<1>0"),
                          "event", "eventCamera")

    def test_event_interaction_and_player_input_must_be_enabled(self):
        pattern = r"m_Enabled: 1(?=\n(?:  .*\n){3}  m_EditorClassIdentifier: .*\.NpcInteraction3D\n"
        pattern += r"(?:  .*\n){3}  onInteracted:\n(?:    .*\n){3}.*ExpeditionEventEntry3D)"
        self.assert_found(self.mutate(MOCK, pattern, "m_Enabled: 0"), "interaction", "m_Enabled")
        player = r"m_Enabled: 1(?=\n(?:  .*\n){3}  m_EditorClassIdentifier: .*\.PlayerInput$)"
        self.assert_found(self.mutate(MOCK, player, "m_Enabled: 0"), "event", "knight")

    def test_same_scene_entrance_needs_a_player_interaction_target(self):
        self.assert_found(self.mutate(MOCK, r"^  - \{fileID: 1995592561\}\n", ""),
                          "event", "interactionTargets")
        player = r"m_Enabled: 1(?=\n(?:  .*\n){3}  m_EditorClassIdentifier: .*\.PlayerCharacterInput3D$)"
        self.assert_found(self.mutate(MOCK, player, "m_Enabled: 0"), "event", "interactionTargets")

    def test_event_entry_needs_full_scene_path(self):
        path = SCENES / "ExpeditionMock3DScene.unity"
        self.assert_found(self.mutate(path, r"  eventScenePath: .*", "  eventScenePath: ExpeditionEvent3DScene"),
                          "scene", "eventScenePath")

    def test_switch_type_and_empty_operation(self):
        path = DATA / "LongExpeditionRelay.prefab"
        self.assert_found(self.mutate(path, r"  interactionType: 5", "  interactionType: 2"),
                          "interaction", "interactionType")
        self.assert_found(guard.inspect(self.catalog, path.with_suffix(".unity"), path.read_text(encoding="utf-8-sig")),
                          "lever", "onPulled")

    def test_direct_event(self):
        self.assert_found(self.mutate(STREAM, r"  - m_Target: .*", "  - m_Target: {fileID: 0}"),
                          "event", "m_Target")
        self.assert_found(self.mutate(STREAM, r"m_MethodName: MarkLocalFlag", "m_MethodName: "), "event", "m_MethodName")

    def test_relay_overrides_lookup_by_instance_and_target(self):
        for name, value in [("m_Target", "objectReference: {fileID: 0}"), ("m_MethodName", "value: "),
                            ("m_StringArgument", "value: ''")]:
            pattern = r"(propertyPath: onPulled\..*\." + name + r"\n(?:      value:.*\n)?      )" + value.split(":")[0] + r":.*"
            self.assert_found(self.mutate(REACH, pattern, r"\g<1>" + value), "event", name)

    def test_missing_lever_and_shop_overrides(self):
        self.assert_found(self.mutate(REACH, r"(?:^    - target: .*\n      propertyPath: onPulled\..*\n      value:.*\n      objectReference: .*\n)+", ""),
                          "lever", "onPulled")
        self.assert_found(self.mutate(REACH, r"(propertyPath: catalog\n      value:.*\n      objectReference: ).*", r"\g<1>{fileID: 0}"),
                          "reference", "catalog")

    def test_flag_and_actor_data(self):
        self.assert_found(self.mutate(REACH, r"      flagId: .*", "      flagId: ''"), "flag", "flagId")
        self.assert_found(self.mutate(STREAM, r"  characterInfo: .*", "  characterInfo: {fileID: 11400000, guid: " + "a"*32 + ", type: 2}"),
                          "reference", "characterInfo")

    def test_ladder_requires_two_distinct_interaction_endpoints(self):
        path = DATA / "ReachFerry.prefab"
        scene = path.with_suffix(".unity")
        text = path.read_text(encoding="utf-8-sig")
        self.assertEqual(guard.inspect(self.catalog, scene, text), [])
        for invalid in (re.sub(r"  bottom: .*", "  bottom: {fileID: 0}", text, count=1),
                        re.sub(r"(  bottom: (.*)\n  top: ).*", r"\g<1>\g<2>", text, count=1)):
            self.assert_found(guard.inspect(self.catalog, scene, invalid), "interaction", "onInteracted")

    def test_invalid_prefab_and_no_action(self):
        self.assert_found(self.mutate(REACH, r"  m_SourcePrefab: .*", "  m_SourcePrefab: {fileID: 100100000, guid: " + "b"*32 + ", type: 3}"),
                          "prefab", "m_SourcePrefab")
        path = DATA / "LongExpeditionRelay.prefab"
        text = path.read_text(encoding="utf-8-sig")
        # Removing both the Lever component and its slot leaves a valid-looking, inert Switch.
        text = re.sub(r"(?m)^  - component: .*\n(?=  m_Layer:)", "", text, count=1)
        text = re.sub(r"(?m)^--- !u!114 &\d+\nMonoBehaviour:\n(?:  .*\n)*?  m_EditorClassIdentifier: .*Lever3D\n(?:  .*\n)*", "", text, count=1)
        self.assert_found(guard.inspect(self.catalog, path.with_suffix(".unity"), text), "interaction", "onInteracted")

    def test_json_cli_and_unreadable_asset(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "test.unity"
            cmd = [sys.executable, "-B", guard.__file__, "--json", str(path)]
            result = subprocess.run(cmd, capture_output=True, text=True)
            self.assertEqual(result.returncode, 2)
            self.assertIn("error", json.loads(result.stdout))
            path.write_text("%YAML 1.1\n--- !u!1 &1\nGameObject:\n  m_Name: Gate\n  m_Component:\n  - component: {fileID: -911}\n", encoding="utf-8")
            result = subprocess.run(cmd, capture_output=True, text=True)
            self.assertEqual(result.returncode, 1)
            issue = next(i for i in json.loads(result.stdout)["issues"] if i["code"] == "missing-local")
            self.assertEqual((issue["object"], issue["line"]), ("Gate", 6))


if __name__ == "__main__":
    unittest.main()
