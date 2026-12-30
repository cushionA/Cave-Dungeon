import hashlib
import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import check_reference_links as checker
from check_reference_links import check_links


class ReferenceLinkTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        for guide in checker.GUIDES:
            self.write(guide, "")
        self.write("AGENTS.md", "# 参照先\n")
        self.write("CLAUDE.md", "[参照先](AGENTS.md#参照先)\n")
        self.write("CLAUDE-WORKFLOWS.md", "[画面](.claude/rules/game-ui.md)\n")
        self.write(".claude/rules/game-ui.md", "[手順](../../CLAUDE.md)\n")

    def write(self, name, content):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def test_relative_links_accept_directories_and_japanese_headings(self):
        self.write(
            "AGENTS.md",
            "# 参照先\n[設計](docs/) [資料](<docs/山田 太郎.md#aiの受入条件>)\n"
            "[同名見出し](docs/山田%20太郎.md#aiの受入条件-1)\n",
        )
        self.write("docs/山田 太郎.md", "# AIの受入条件\n## AIの受入条件\n")

        self.assertEqual([], check_links(self.root))

    def test_code_examples_and_external_links_are_ignored(self):
        self.write(
            "CLAUDE.md",
            "`[例](missing-inline.md)`\n"
            "````md\n```\n[例](missing-fenced.md)\n````\n"
            "~~~\n[例](missing-tilde.md)\n~~~\n"
            "    [例](missing-indented.md)\n"
            "[外部](https://example.org/missing.md#example)\n"
            "`[例](missing-inline.md)` [参照先](AGENTS.md#参照先)\n",
        )

        self.assertEqual([], check_links(self.root))

    def test_cli_fails_on_missing_file_and_anchor(self):
        self.write(
            "AGENTS.md",
            "# 参照先\n[ファイル](missing.md)\n[見出し](docs/design.md#存在しない見出し)\n",
        )
        self.write("docs/design.md", "# 実際の見出し\n```md\n# 存在しない見出し\n```\n")
        script = self.root / "tools/check_reference_links.py"
        script.parent.mkdir()
        shutil.copyfile(Path(__file__).with_name(script.name), script)

        result = subprocess.run(
            [sys.executable, "-X", "utf8", "-B", str(script)],
            check=False, capture_output=True, encoding="utf-8",
        )

        self.assertEqual(1, result.returncode)
        self.assertIn("AGENTS.md:2:", result.stderr)
        self.assertIn("missing.md", result.stderr)
        self.assertIn("AGENTS.md:3:", result.stderr)
        self.assertIn("docs/design.md#存在しない見出し", result.stderr)

    def test_required_guide_must_exist(self):
        (self.root / "AGENTS.md").unlink()

        self.assertIn("AGENTS.md", "\n".join(check_links(self.root)))

    def test_nested_list_links_are_checked(self):
        self.write("AGENTS.md", "# 参照先\n- Topic\n  - Detail\n    - [Missing](missing.md)\n")

        self.assertIn("AGENTS.md:4:", "\n".join(check_links(self.root)))

    def test_production_links_skip_only_history_and_proposals_and_resume_at_sibling(self):
        self.write("designs/systems/MapSystem.md",
                   "## 履歴｜旧2D\n### 旧設定\n[旧](missing.md)\n"
                   "## 提案｜未実装\n[案](planned.md)\n## 3D\n[現在](current.md)\n")
        issues = check_links(self.root)
        self.assertEqual(1, len(issues))
        self.assertIn("MapSystem.md:7:", issues[0])

    def test_design_guides_check_current_routes_alongside_versioned_2d_sources(self):
        guides = ("designs/game-design.md", "designs/dependency-graph.md",
                  *(f"designs/sprints/section-{i}.md" for i in range(1, 5)),
                  "designs/systems/AICore.md", "designs/systems/CoopAction.md",
                  "Architect/02_ベースキャラクターとアクションシステム.md")
        for guide in guides:
            self.write(guide, "[2D試作](https://example.org/old/blob/1234/Order.cs)\n"
                       "[3Dの実装](missing.cs)\n")
        issues = list(checker.link_diagnostics(self.root))
        self.assertCountEqual([(guide, 2, "LINK_PATH") for guide in guides],
                              [(issue.file, issue.line, issue.rule) for issue in issues])

    def test_exceptions_require_rule_target_and_reason_on_same_line(self):
        self.write("README.md",
                   "[A](old.md) [B](other.md) <!-- ref:ignore LINK_PATH old.md 移行待ち #640 -->\n"
                   "[A](old.md)\n[A](old.md) <!-- ref:ignore LINK_PATH old.md -->\n")
        issues = check_links(self.root)
        self.assertTrue(any("other.md" in issue for issue in issues))
        self.assertFalse(any(":1:" in issue and "old.md" in issue for issue in issues))
        self.assertTrue(any(":2:" in issue and "old.md" in issue for issue in issues))
        self.assertTrue(any(":3:" in issue and "old.md" in issue for issue in issues))
        self.assertTrue(any("IGNORE_FORMAT" in issue for issue in issues))

    def test_invalid_exception_cannot_consume_a_second_link_or_comment(self):
        self.write("README.md", "[A](a.md) <!-- ref:ignore LINK_PATH a.md --> [B](b.md) <!-- comment -->")
        issues = list(checker.link_diagnostics(self.root))
        self.assertEqual(["IGNORE_FORMAT", "LINK_PATH", "LINK_PATH"], [i.rule for i in issues])


class ApiReferenceTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        for guide in checker.GUIDES:
            self.write(guide, "")
        self.save = "Assets/MyAsset/Core/Save/SaveManager.cs"
        self.attack = "Assets/MyAsset/Core/Combat/AttackMotionData.cs"
        self.write(self.save, """
            public class SaveManager {
                // public void Save(string slotId) {}
                public SaveSlotData Save(int slotIndex) { return null; }
                public bool Load(int slotIndex) => true;
            }""")
        self.write(self.attack, """
            public struct AttackMotionData {
                /* public bool isAutoChain; */
                [MinValue(0)] public float motionValue;
                public int maxHitCount;
                private bool isAutoChain;
                public string label = "public bool removed;";
            }
            public struct Other { public bool isAutoChain; }""")
        self.api = "docs/wiki/API早見表.md"
        self.combat = "docs/wiki/戦闘システム.md"
        self.signatures = ("## SaveManager\n| API | 用途 |\n|---|---|\n"
                           "| `SaveManager.Save(int slotIndex)` | 保存 |\n"
                           "| `SaveManager.Load(int slotIndex)` | 復元 |\n")
        self.fields = ("### AttackMotionData\n| フィールド | 説明 |\n|---|---|\n"
                       "| motionValue | 倍率 |\n| maxHitCount | 上限 |\n")
        self.write(self.api, self.signatures)
        self.write(self.combat, self.fields)
        self.write("designs/call-paths.json", "[]")

    def write(self, name, content):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def test_original_mismatches_point_to_source_and_clear_after_correction(self):
        self.write(self.api, self.signatures.replace("int slotIndex", "string slotId"))
        self.write(self.combat, self.fields + "| isAutoChain | 自動遷移 |\n| removed | 文字列内 |\n")
        issues = checker.check_references(self.root)
        self.assertEqual(["API_SIGNATURE"] * 2 + ["API_FIELD"] * 2, [i.rule for i in issues])
        self.assertTrue(all(i.severity == "error" and i.action for i in issues))
        self.assertEqual((self.api, 4, "SaveManager", self.save),
                         (issues[0].file, issues[0].line, issues[0].section, issues[0].target))
        self.assertIn("string", issues[0].observed)
        self.assertIn("int", issues[0].observed)
        self.assertIn("isAutoChain", issues[2].observed)
        self.write(self.api, self.signatures)
        self.write(self.combat, self.fields)
        self.assertEqual([], checker.check_references(self.root))

    def test_history_proposal_and_examples_do_not_claim_current_apis(self):
        self.write(self.api, self.signatures + "\n```csharp\n| `SaveManager.Save(string id)` | 例 |\n```\n"
                   "## 履歴｜旧試作\n" + self.signatures.replace("## ", "### ").replace("int", "string"))
        self.write(self.combat, self.fields + "## 提案｜未実装\n" + self.fields + "| isAutoChain | 案 |\n")
        self.assertEqual([], checker.check_references(self.root))

    def test_missing_contract_table_is_not_a_silent_pass(self):
        self.write(self.combat, "### AttackMotionData\n")
        self.assertEqual(["API_TABLE"], [i.rule for i in checker.check_references(self.root)])

    def test_unknown_declaration_or_reference_syntax_is_undetermined(self):
        self.write(self.save, "public class SaveManager { public void Save(ref int index) {} "
                   "public bool Load(int slotIndex) => true; }")
        self.write(self.combat, self.fields + "| getValue<T>() | 範囲外 |\n")
        self.assertEqual(["undetermined"] * 2, [i.severity for i in checker.check_references(self.root)])

    def test_property_with_matching_name_does_not_validate_a_field(self):
        self.write(self.attack, "public struct AttackMotionData { public float motionValue { get; set; } "
                   "public int maxHitCount; }")
        issues = checker.check_references(self.root)
        self.assertEqual([("API_SYNTAX", "undetermined", 4)],
                         [(i.rule, i.severity, i.line) for i in issues])

    def test_omitted_outer_table_pipe_does_not_hide_a_bad_signature(self):
        self.write(self.api, self.signatures.replace("| `SaveManager.Save(int slotIndex)` | 保存 |",
                                                     "`SaveManager.Save(string slotId)` | 保存"))
        issues = checker.check_references(self.root)
        self.assertEqual([("API_SIGNATURE", 4)], [(i.rule, i.line) for i in issues])

    def test_stale_hash_is_advisory_grouped_by_source_and_never_updated(self):
        path = self.write("designs/call-paths.json", json.dumps([
            {"feature": key, "path": {"key": key, "verification": "logic_tested", "verification_hashes": {
                self.save: "a" * 64, self.attack: hashlib.sha256((self.root / self.attack).read_bytes()).hexdigest()
            }}} for key in ("one", "two")]))
        before = path.read_bytes()
        issues = checker.check_references(self.root)
        self.assertEqual([("review", "SOURCE_CHANGED", self.save)],
                         [(i.severity, i.rule, i.target) for i in issues])
        self.assertIn("one", issues[0].observed)
        self.assertEqual(before, path.read_bytes())

    def test_json_cli_distinguishes_unresolved_and_unsupported(self):
        script = self.root / "tools/check_reference_links.py"
        script.parent.mkdir()
        shutil.copyfile(Path(__file__).with_name(script.name), script)
        self.write(self.api, self.signatures.replace("int slotIndex", "List<int> ids"))
        for bad, code in ((False, 0), (True, 1)):
            if bad:
                self.write(self.combat, self.fields + "| isAutoChain | 自動遷移 |\n")
            result = subprocess.run([sys.executable, "-B", str(script), "--json"],
                                    capture_output=True, encoding="utf-8")
            self.assertEqual(code, result.returncode, result.stderr)
            report = json.loads(result.stdout)
            self.assertEqual(2, report["counts"]["undetermined"])
            self.assertEqual(int(bad), report["counts"]["error"])
            self.assertEqual(self.api, report["diagnostics"][0]["file"])
