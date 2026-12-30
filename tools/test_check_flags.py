"""Tests for tools/check_flags.py."""

import contextlib
import importlib.util
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

TOOL = Path(__file__).resolve().parent / "check_flags.py"
SPEC = importlib.util.spec_from_file_location("check_flags", TOOL)
check_flags = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = check_flags  # dataclasses resolve annotations through sys.modules
SPEC.loader.exec_module(check_flags)

CONDITIONS = """%YAML 1.1
--- !u!114 &1
MonoBehaviour:
  conditions:
    mode: 0
    requirements:
    - scope: 0
      flagId: story.seal-opened
      expectsFalse: 0
    - scope: 1
      flagId: ally.unlocked.goblin
      expectsFalse: 0
  completionFlag: story.seal-opened
"""

EVENT = """%YAML 1.1
--- !u!114 &2
MonoBehaviour:
  onDefeated:
    m_PersistentCalls:
      m_Calls:
      - m_Target: {fileID: 3}
        m_MethodName: MarkLocalFlag
        m_Arguments:
          m_StringArgument: room.guard.defeated
      - m_Target: {fileID: 3}
        m_MethodName: SetActive
        m_Arguments:
          m_StringArgument: not-a-flag
"""

OVERRIDE = """%YAML 1.1
--- !u!1001 &4
PrefabInstance:
  m_Modification:
    m_Modifications:
    - target: {fileID: 5}
      propertyPath: conditions.requirements.Array.data[0].flagId
      value: story.seal-opend
      objectReference: {fileID: 0}
"""


def registry(**changes):
    data = {
        "scanRoots": ["Assets"],
        "flags": [
            {"id": "story.seal-opened", "scope": "global", "description": "封印を開いた"},
            {"id": "room.guard.defeated", "scope": "local", "description": "見張りを倒した"},
        ],
        "families": [
            {
                "prefix": "ally.unlocked.",
                "scope": "global",
                "suffix": "種族 ID",
                "description": "仲間を解放した",
                "source": "Assets/Code/Unlocks.cs",
            }
        ],
    }
    data.update(changes)
    return data


class ScanAssetTests(unittest.TestCase):
    def test_reads_conditions_fields_events_and_overrides(self):
        self.assertEqual(
            check_flags.scan_asset(CONDITIONS),
            [(8, "story.seal-opened", "global"), (11, "ally.unlocked.goblin", "local"), (13, "story.seal-opened", "global")],
        )
        self.assertEqual(check_flags.scan_asset(EVENT), [(10, "room.guard.defeated", "local")])
        self.assertEqual(check_flags.scan_asset(OVERRIDE), [(8, "story.seal-opend", None)])

    def test_prefab_event_groups_by_instance_target_and_call_even_if_reordered(self):
        def edit(target, index, key, value):
            return (f"    - target: {{fileID: {target}, guid: {'a'*32}, type: 3}}\n"
                    f"      propertyPath: 'onPulled.m_PersistentCalls.m_Calls.Array.data[{index}].{key}'\n"
                    f"      value: {value}\n"
                    "      objectReference: {fileID: 0}\n")

        arg = "m_Arguments.m_StringArgument"
        text = ("--- !u!1001 &1\n" + edit(8, 0, arg, "story.seal-opened")
                + edit(8, 1, "m_MethodName", "SetActive") + edit(9, 0, "m_MethodName", "MarkLocalFlag")
                + edit(8, 0, "m_MethodName", "MarkGlobalFlag") + edit(9, 0, arg, "room.guard.defeated")
                + edit(8, 1, arg, "not-a-flag") + "--- !u!1001 &2\n" + edit(8, 0, arg, "also-not-a-flag"))
        self.assertEqual(check_flags.scan_asset(text), [(4, "story.seal-opened", "global"),
                                                       (20, "room.guard.defeated", "local")])

    def test_prefab_global_flag_array_overrides_exclude_size_and_other_fields(self):
        data = ("  propertyPath: 'save.milestoneFlags.Array.data[12]'\n  value: 'story.new'\n"
                "  propertyPath: carryGlobalFlags.Array.data[0]\n  value: story.keep\n"
                "  propertyPath: milestoneFlags.Array.size\n  value: 13\n"
                "  propertyPath: unrelated.Array.data[0]\n  value: another\n")
        self.assertEqual(check_flags.scan_asset(data), [(2, "story.new", "global"), (4, "story.keep", "global")])

    def test_autosave_and_carry_over(self):
        text = ("  milestoneFlags:\n  - story.a\n  - 'story.b'\n  victoryFlag: mine.victory\n"
                "  carryGlobalFlags:\n  - story.c\n  somethingElse:\n  - not.a.flag\n")
        self.assertEqual(check_flags.scan_asset(text), [
            (2, "story.a", "global"), (3, "story.b", "global"), (4, "mine.victory", "local"),
            (6, "story.c", "global")])

    def test_empty_and_quoted_values(self):
        text = "  completionFlag: \n  requiredGlobalFlag: 'story.seal-opened'\n"
        self.assertEqual(check_flags.scan_asset(text), [(2, "story.seal-opened", "global")])


class CheckTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.write("Assets/Code/Unlocks.cs", 'const string k_Prefix = "ally.unlocked.";\n')
        self.write("Assets/Scenes/Room.unity", CONDITIONS)
        self.write("Assets/Scenes/Guard.prefab", EVENT)

    def tearDown(self):
        self.temp.cleanup()

    def write(self, rel, text):
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def problems(self, data=None):
        return check_flags.check(self.root, data or registry())

    def test_only_the_scope_mismatch_is_reported(self):
        # 接頭辞 ally.unlocked. は global なのに、条件では local（scope: 1）で使っている
        problems = self.problems()
        self.assertEqual(len(problems), 1)
        self.assertIn("Room.unity:11: ally.unlocked.goblin を local として使っているが、一覧では global", problems[0])

    def test_typo_in_override_is_reported_as_unregistered(self):
        self.write("Assets/Scenes/Variant.prefab", OVERRIDE)
        problems = self.problems()
        self.assertTrue(any("Variant.prefab:8: 未登録のフラグ ID story.seal-opend" in p for p in problems))

    def test_unused_flag_and_missing_prefix_are_reported(self):
        data = registry()
        data["flags"].append({"id": "story.unused", "scope": "global", "description": "使っていない"})
        self.write("Assets/Code/Unlocks.cs", 'const string k_Prefix = "ally.renamed.";\n')
        problems = "\n".join(self.problems(data))
        self.assertIn("story.unused はどこからも使われていない", problems)
        self.assertIn("接頭辞 ally.unlocked. が Assets/Code/Unlocks.cs にない", problems)

    def test_flag_used_only_by_code_counts_as_used(self):
        data = registry()
        data["flags"].append({"id": "story.code-only", "scope": "global", "description": "コードで立てる"})
        self.write("Assets/Code/Story.cs", 'flags.SetGlobalFlag("story.code-only", true);\n')
        self.assertFalse(any("story.code-only" in p for p in self.problems(data)))

    def test_broken_registry_entries_are_reported(self):
        broken = registry(
            flags=[
                {"id": "story.a", "scope": "world", "description": "x"},
                {"id": "story.a", "scope": "global", "description": "x"},
                {"id": "ally.unlocked.goblin", "scope": "global", "description": "x"},
            ],
            families=[{"prefix": "ally.unlocked", "scope": "global", "description": "x"}],
        )
        errors = "\n".join(check_flags.registry_errors(broken, self.root))
        self.assertIn("scope は global か local", errors)
        self.assertIn("story.a が重複", errors)
        self.assertIn("prefix は . で終わる", errors)

    def test_main_exit_codes(self):
        self.write("designs/flags.json", json.dumps(registry()))
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(check_flags.main(self.root), 1)
        self.write("Assets/Scenes/Room.unity", CONDITIONS.replace("- scope: 1", "- scope: 0"))
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(check_flags.main(self.root), 0)
        self.write("designs/flags.json", "{")
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as raised:
            check_flags.main(self.root)
        self.assertEqual(raised.exception.code, 2)


class RepositoryTests(unittest.TestCase):
    def test_repository_flags_match_the_registry(self):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            self.assertEqual(check_flags.main(), 0, out.getvalue())


if __name__ == "__main__":
    unittest.main()
